using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace SharpDb.EntityFrameworkCore;

internal sealed class ChangeJournal : IChangeJournal
{
    private const int InitialCapacity = 32;

    private readonly DbContext _db;
    private readonly Stack<Operation> _ops = new(InitialCapacity);
    private readonly HashSet<PropertyChange> _propertyChanges = new(InitialCapacity);

    private readonly EventHandler<EntityTrackedEventArgs> _onEntityTracked;
    private readonly EventHandler<EntityStateChangedEventArgs> _onEntityStateChanged;
    private readonly PropertyChangingEventHandler _onPropertyChanging;

    private int _currentSavepointId;

    public ChangeJournal(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        _db = db;
        _onEntityTracked = OnEntityTracked;
        _onEntityStateChanged = OnEntityStateChanged;
        _onPropertyChanging = OnEntityPropertyChanging;
    }

    public void Start()
    {
        if (_db.ChangeTracker.AutoDetectChangesEnabled) _db.ChangeTracker.DetectChanges();

        if (_currentSavepointId == 0)
        {
            _db.ChangeTracker.Tracked += _onEntityTracked;
            _db.ChangeTracker.StateChanged += _onEntityStateChanged;
        }

        _ops.Push(Operation.SavePoint(ref _currentSavepointId));

        (bool prevDetectChanges, _db.ChangeTracker.AutoDetectChangesEnabled) = (_db.ChangeTracker.AutoDetectChangesEnabled, false);
        try
        {
            foreach (var entry in _db.ChangeTracker.Entries())
            {
                _ops.Push(Operation.StateRestore(entry, entry.State));
                CaptureValues(entry);
            }
        }
        finally
        {
            _db.ChangeTracker.AutoDetectChangesEnabled = prevDetectChanges;
        }
    }

    public void Stop()
    {
        _db.ChangeTracker.Tracked -= _onEntityTracked;
        _db.ChangeTracker.StateChanged -= _onEntityStateChanged;

        // Release savepoint
        while (_ops.TryPop(out var op))
        {
            if (op.Type == OperationType.SavePoint)
            {
                _currentSavepointId = (int)op.Data! - 1;
                break;
            }
            ReleaseOperation(op);
        }

        // Reduce capacity to avoid memory overhead
#if NET10_0_OR_GREATER
        _propertyChanges.TrimExcess(InitialCapacity);
        _ops.TrimExcess(InitialCapacity * 2);
#else
        _propertyChanges.TrimExcess();
        _ops.TrimExcess();
#endif

        if (_currentSavepointId > 0)
        {
            _db.ChangeTracker.Tracked += _onEntityTracked;
            _db.ChangeTracker.StateChanged += _onEntityStateChanged;
        }
    }

    public void Restore()
    {
        if (_ops.TryPeek(out var op) && op.Type != OperationType.SavePoint)
        {
            _db.ChangeTracker.Tracked -= _onEntityTracked;
            _db.ChangeTracker.StateChanged -= _onEntityStateChanged;

            Navigations.Snapshot[]? snapshots = null;
            int snapshotCount = 0;

            static void AddSnapshot(ref Navigations.Snapshot[]? snapshots, ref int count, Navigations.Snapshot snapshot)
            {
                if (snapshots is null || count == snapshots.Length)
                {
                    Navigations.Snapshot[] bigger = ArrayPool<Navigations.Snapshot>.Shared.Rent(snapshots is null ? 4 : snapshots.Length * 2);
                    if (snapshots is not null)
                    {
                        Array.Copy(snapshots, bigger, count);
                        ArrayPool<Navigations.Snapshot>.Shared.Return(snapshots, clearArray: true);
                    }
                    snapshots = bigger;
                }
                snapshots[count] = snapshot;
                count++;
            }

            try
            {
                while (_ops.TryPop(out op))
                {
                    if (op.Type == OperationType.SavePoint)
                    {
                        _ops.Push(op);
                        break;
                    }
                    if (op.Type == OperationType.NavigationRestore)
                    {
                        AddSnapshot(ref snapshots, ref snapshotCount, (Navigations.Snapshot)op.Data!);
                        continue;
                    }
                    if (op.NavigationSnapshot is { } snapshot)
                        AddSnapshot(ref snapshots, ref snapshotCount, snapshot);
                    UndoOperation(op);
                }

                _db.ChangeTracker.Tracked += _onEntityTracked;
                _db.ChangeTracker.StateChanged += _onEntityStateChanged;

                if (snapshots is not null)
                {
                    for (int i = 0; i < snapshotCount; i++) Navigations.Restore(snapshots[i]);
                }
            }
            finally
            {
                if (snapshots is not null)
                {
                    Array.Clear(snapshots, 0, snapshotCount);
                    ArrayPool<Navigations.Snapshot>.Shared.Return(snapshots);
                }
            }
        }
    }

    private void OnEntityTracked(object? sender, EntityTrackedEventArgs e)
    {
        _ops.Push(Operation.Detach(e.Entry));
        CaptureValues(e.Entry);
    }

    private void OnEntityStateChanged(object? sender, EntityStateChangedEventArgs e)
    {
        _ops.Push(Operation.StateRestore(e.Entry, e.OldState));
    }

    private void OnEntityPropertyChanging(object? sender, PropertyChangingEventArgs e)
    {
        if (sender is null || e.PropertyName is null) return;

        // Take snapshot on FIRST change of property only
        PropertyChange key = new(sender, _currentSavepointId, e.PropertyName);
        if (_propertyChanges.Add(key))
        {
            EntityEntry entry;

            // Lookup only, no detection needed
            (bool autoDetect, _db.ChangeTracker.AutoDetectChangesEnabled) = (_db.ChangeTracker.AutoDetectChangesEnabled, false);
            try { entry = _db.Entry(sender); }
            finally { _db.ChangeTracker.AutoDetectChangesEnabled = autoDetect; }

            // Ignore properties that are not part of model. This may be changed in the future.
            var prop = entry.Metadata.FindProperty(e.PropertyName);
            if (prop is not null)
            {
                object? currentValue = entry.CurrentValues[e.PropertyName];
                _ops.Push(Operation.PropertyRestore(entry, e.PropertyName, currentValue, OriginalOf(entry, e.PropertyName, currentValue)));
            }
        }
    }

    private void CaptureValues(in EntityEntry entry)
    {
        Navigations.Snapshot? navigations = Navigations.Capture(entry);
        if (entry.Entity is INotifyPropertyChanging notifier)
        {
            if (_propertyChanges.Add(PropertyChange.Marker(notifier)))
            {
                notifier.PropertyChanging += _onPropertyChanging;
                _ops.Push(Operation.UnregisterPropertyTracking(entry));
            }

            foreach (var property in GeneratedValues.GetProperties(entry.Metadata))
            {
                PropertyChange change = new(notifier, _currentSavepointId, property.Name);
                if (_propertyChanges.Add(change))
                {
                    object? restore = GeneratedValues.GetRestoreValue(entry, property);
                    _ops.Push(Operation.PropertyRestore(entry, property.Name, restore, OriginalOf(entry, property.Name, restore)));
                }
            }

            if (navigations is not null) _ops.Push(Operation.NavigationRestore(navigations));
        }
        else
        {
            PropertyValues snapshot = entry.CurrentValues.Clone();

            foreach (var property in GeneratedValues.GetProperties(entry.Metadata))
            {
                snapshot[property.Name] = GeneratedValues.GetRestoreValue(entry, property);
            }

            _ops.Push(Operation.SnapshotRestore(entry, snapshot, OriginalSnapshot(entry), navigations));
        }
    }

    private void ReleaseOperation(in Operation op)
    {
        switch (op.Type)
        {
            case OperationType.UnregisterPropertyTracking:
                ((INotifyPropertyChanging)op.Entry.Entity).PropertyChanging -= _onPropertyChanging;
                _propertyChanges.Remove(PropertyChange.Marker(op.Entry.Entity));
                break;
            case OperationType.PropertyRestore:
                {
                    (string propertyName, _, _) = ((string, object?, object?))op.Data!;
                    _propertyChanges.Remove(new PropertyChange(op.Entry.Entity, _currentSavepointId, propertyName));
                }
                break;
            case OperationType.SnapshotRestore:
                if (op.NavigationSnapshot is { } snapshot)
                    Navigations.Release(snapshot);
                break;
            case OperationType.NavigationRestore:
                Navigations.Release((Navigations.Snapshot)op.Data!);
                break;
        }
    }

    private void UndoOperation(in Operation op)
    {
        switch (op.Type)
        {
            case OperationType.Detach:
                op.Entry.State = EntityState.Detached;
                break;
            case OperationType.StateRestore:
                op.Entry.State = op.State;
                break;
            case OperationType.UnregisterPropertyTracking:
                ((INotifyPropertyChanging)op.Entry.Entity).PropertyChanging -= _onPropertyChanging;
                _propertyChanges.Remove(PropertyChange.Marker(op.Entry.Entity));
                break;
            case OperationType.PropertyRestore:
                {
                    INotifyPropertyChanging notifier = (INotifyPropertyChanging)op.Entry.Entity;
                    (string propertyName, object? value, object? original) = ((string, object?, object?))op.Data!;
                    notifier.PropertyChanging -= _onPropertyChanging;
                    if (_propertyChanges.Remove(new PropertyChange(notifier, _currentSavepointId, propertyName)))
                    {
                        op.Entry.OriginalValues[propertyName] = original;
                        op.Entry.CurrentValues[propertyName] = value;
                    }
                    if (_propertyChanges.Contains(PropertyChange.Marker(notifier)))
                        notifier.PropertyChanging += _onPropertyChanging;
                }
                break;
            case OperationType.SnapshotRestore:
                {
                    // Original values are restored too: a later state restore (e.g. to Unchanged)
                    // copies original values over current ones, which would undo this restore.
                    (PropertyValues current, PropertyValues? original) = ((PropertyValues, PropertyValues?))op.Data!;
                    op.Entry.OriginalValues.SetValues(original ?? current);
                    op.Entry.CurrentValues.SetValues(current);
                }
                break;
        }
    }

    // Original values only differ from current ones for Modified/Deleted entities; otherwise the
    // current value is the original, so nothing extra needs to be captured.
    private static bool HasDistinctOriginals(in EntityEntry entry)
        => entry.State is EntityState.Modified or EntityState.Deleted;

    private static object? OriginalOf(in EntityEntry entry, string propertyName, object? current)
        => HasDistinctOriginals(entry) ? entry.OriginalValues[propertyName] : current;

    private static PropertyValues? OriginalSnapshot(in EntityEntry entry)
        => HasDistinctOriginals(entry) ? entry.OriginalValues.Clone() : null;

    private enum OperationType { SavePoint, Detach, StateRestore, SnapshotRestore, UnregisterPropertyTracking, PropertyRestore, NavigationRestore }

    private readonly struct Operation(OperationType type)
    {
        public readonly OperationType Type = type;
        public EntityEntry Entry { get; private init; } = null!;
        public EntityState State { get; private init; }
        public object? Data { get; private init; }
        public Navigations.Snapshot? NavigationSnapshot { get; private init; }

        public static Operation SavePoint(ref int savePointId)
            => new(OperationType.SavePoint) { Data = Interlocked.Increment(ref savePointId) };

        public static Operation Detach(EntityEntry entry)
            => new(OperationType.Detach) { Entry = entry };

        public static Operation StateRestore(EntityEntry entry, EntityState previousState)
            => new(OperationType.StateRestore) { Entry = entry, State = previousState };

        public static Operation SnapshotRestore(EntityEntry entry, PropertyValues snapshot, PropertyValues? original, Navigations.Snapshot? navigations)
            => new(OperationType.SnapshotRestore) { Entry = entry, Data = (snapshot, original), NavigationSnapshot = navigations };

        public static Operation UnregisterPropertyTracking(EntityEntry entry)
            => new(OperationType.UnregisterPropertyTracking) { Entry = entry };

        public static Operation PropertyRestore(EntityEntry entry, string propertyName, object? currentValue, object? originalValue)
            => new(OperationType.PropertyRestore) { Entry = entry, Data = (propertyName, currentValue, originalValue) };

        public static Operation NavigationRestore(Navigations.Snapshot snapshot)
            => new(OperationType.NavigationRestore) { Data = snapshot };
    }

    private readonly record struct PropertyChange(object Entity, int SavePointId, string PropertyName)
    {
        public static PropertyChange Marker(object entity) => new(entity, 0, "");
    }

    private static class GeneratedValues
    {
        private static readonly ConcurrentDictionary<Type, object?> s_defaults = [];
        private static readonly ConcurrentDictionary<IEntityType, IProperty[]> s_tracked = [];

        /// <summary>
        /// Properties EF can write without raising <c>PropertyChanging</c>: keys, foreign keys
        /// (key propagation) and store-generated values.
        /// </summary>
        public static IProperty[] GetProperties(IEntityType entityType)
            => s_tracked.GetOrAdd(entityType, static t =>
            [
                .. t.GetProperties()
                    .Where(p => p.IsKey()
                        || p.IsForeignKey()
                        || p.ValueGenerated != ValueGenerated.Never)
            ]);

        /// <summary>
        /// Value to restore a key property to. A key still holding an EF-assigned temporary
        /// placeholder is reset to its sentinel (the value EF treats as "not set", so re-adding
        /// the entity generates a fresh key); any other value is kept as is.
        /// </summary>
        public static object? GetRestoreValue(EntityEntry entry, IProperty property)
        {
            if (!entry.Property(property.Name).IsTemporary)
                return entry.CurrentValues[property.Name];
            if (property.Sentinel is not null)
                return property.Sentinel;
            if (property.IsNullable)
                return null;
            return s_defaults.GetOrAdd(property.ClrType, static t =>
            {
                if (!t.IsValueType) return null;
                if (Nullable.GetUnderlyingType(t) is not null) return null;
                return RuntimeHelpers.GetUninitializedObject(t);
            });
        }
    }

    private static class Navigations
    {
        private static readonly ConcurrentDictionary<IEntityType, Navigable[]> s_navigable = [];
        private static readonly ConcurrentDictionary<INavigationBase, Accessors> s_accessors = [];

        public static Snapshot? Capture(in EntityEntry entry)
        {
            Navigable[] navigations = GetNavigable(entry.Metadata);
            if (navigations.Length == 0) return null;

            int index = 0;
            bool hasNullNavigations = false;
            Item[] values = ArrayPool<Item>.Shared.Rent(navigations.Length);
            try
            {
                foreach (Navigable navigation in navigations)
                {
                    CaptureValue(entry, navigation, values, ref index, ref hasNullNavigations);
                }
                return new Snapshot(entry, values, index, hasNullNavigations);
            }
            catch
            {
                ArrayPool<Item>.Shared.Return(values);
                throw;
            }
        }

        public static void Restore(Snapshot snapshot)
        {
            try
            {
                object entity = snapshot.Entry.Entity;
                Item[] values = snapshot.Values;

                for (int i = 0; i < snapshot.Count; i++)
                {
                    (INavigationBase navigation, object? value) = values[i];
                    if (navigation.IsCollection)
                        RestoreCollection(entity, navigation, value as object?[]);
                    else if (GetAccessors(navigation).Setter is { } setter)
                        setter(entity, value);
                }

                if (snapshot.HasNullNavigations)
                {
                    if (s_navigable.TryGetValue(snapshot.Entry.Metadata, out Navigable[]? navs))
                    {
                        foreach ((INavigationBase navigationBase, _) in navs)
                        {
                            RestoreNull(entity, snapshot, navigationBase);
                        }
                    }
                }
            }
            finally
            {
                Release(snapshot);
            }
        }

        public static void Release(Snapshot snapshot)
        {
            Array.Clear(snapshot.Values, 0, snapshot.Count);
            ArrayPool<Item>.Shared.Return(snapshot.Values);
        }

        private static void CaptureValue(in EntityEntry entry, Navigable navigable, Item[] values, ref int index, ref bool hasNullNavigations)
        {
            INavigationBase navigation = navigable.Navigation;
            object? value = navigable.Accessors.Getter!(entry.Entity);

            if (navigation.IsCollection)
            {
                if (value is null)
                {
                    hasNullNavigations = true;
                    return;
                }
                object?[]? items = value is IEnumerable enumerable ? [.. enumerable.Cast<object?>()] : null;
                values[index++] = new Item(navigation, items);
            }
            else if (value is not null)
            {
                values[index++] = new Item(navigation, value);
            }
            else
            {
                hasNullNavigations = true;
            }
        }

        private static void RestoreNull(object entity, Snapshot snapshot, INavigationBase navigation)
        {
            if (GetAccessors(navigation).Setter is not { } setter) return;
            for (int i = 0; i < snapshot.Count; i++)
            {
                if (ReferenceEquals(snapshot.Values[i].Navigation, navigation)) return;
            }
            setter(entity, null);
        }

        private static void RestoreCollection(object entity, INavigationBase navigation, object?[]? snapshotItems)
        {
            Accessors accessors = GetAccessors(navigation);
            if (snapshotItems is null)
            {
                accessors.Setter?.Invoke(entity, null);
                return;
            }
            if (accessors.Getter is not { } getter) return;

            object? current = getter(entity);
            if (current is null)
            {
                if (accessors.Setter is not { } recreateSetter) return;
                if (CreateCollection(navigation) is not { } collection) return;
                recreateSetter(entity, collection);
                current = collection;
            }
            if (current is not IEnumerable currentEnumerable) return;
            if (navigation.GetCollectionAccessor() is not { } accessor) return;

            HashSet<object?> snapshotSet = new(snapshotItems, ReferenceEqualityComparer.Instance);
            HashSet<object?> currentItemSet = new(ReferenceEqualityComparer.Instance);
            foreach (object? item in currentEnumerable)
            {
                currentItemSet.Add(item);
                if (item is null || snapshotSet.Contains(item))
                    continue;
                accessor.Remove(entity, item);
            }
            foreach (object? item in snapshotItems)
            {
                if (item is null || currentItemSet.Contains(item))
                    continue;
                accessor.Add(entity, item, false);
            }
        }

        private static object? CreateCollection(INavigationBase navigation)
        {
            Type? type = navigation.PropertyInfo?.PropertyType ?? navigation.FieldInfo?.FieldType;
            switch (type)
            {
                case { IsInterface: false, IsAbstract: false }:
                    try
                    {
                        return Activator.CreateInstance(type);
                    }
                    catch { break; }
                case { IsGenericType: true }:
                    try
                    {
                        Type elementType = type.GetGenericArguments()[0];
                        Type implementation = type.GetGenericTypeDefinition() == typeof(ISet<>)
                            ? typeof(HashSet<>)
                            : typeof(List<>);
                        return Activator.CreateInstance(implementation.MakeGenericType(elementType));
                    }
                    catch { break; }
            }
            return null;
        }

        private static Navigable[] GetNavigable(IEntityType entityType)
            => s_navigable.GetOrAdd(entityType, static t =>
            [
                .. t.GetNavigations()
                    .Concat(t.GetSkipNavigations().Cast<INavigationBase>())
                    .Select(navigation => (navigation, accessors: GetAccessors(navigation)))
                    .Where(x => x.accessors.Getter is not null)
                    .Select(x => new Navigable(x.navigation, x.accessors))
            ]);

        private static Accessors GetAccessors(INavigationBase navigation)
            => s_accessors.GetOrAdd(navigation, static n => CreateAccessors(n));

        private static Accessors CreateAccessors(INavigationBase navigation)
        {
            ParameterExpression entityParameter = Expression.Parameter(typeof(object), "entity");
            Expression? memberExpression = null;
            Type? memberType = null;
            bool canWrite = false;

            if (navigation.PropertyInfo is { } property)
            {
                memberExpression = Expression.Property(
                    Expression.Convert(entityParameter, property.DeclaringType!), property);
                memberType = property.PropertyType;
                canWrite = property.CanWrite;
            }
            else if (navigation.FieldInfo is { } field)
            {
                memberExpression = Expression.Field(
                    Expression.Convert(entityParameter, field.DeclaringType!), field);
                memberType = field.FieldType;
                canWrite = !field.IsInitOnly;
            }

            if (memberExpression is null || memberType is null)
                return new Accessors(null, null);

            Func<object, object?> getter = Expression
                .Lambda<Func<object, object?>>(Expression.Convert(memberExpression, typeof(object)), entityParameter)
                .Compile();
            if (!canWrite)
                return new Accessors(getter, null);

            ParameterExpression valueParameter = Expression.Parameter(typeof(object), "value");
            Action<object, object?> setter = Expression
                .Lambda<Action<object, object?>>(
                    Expression.Assign(memberExpression, Expression.Convert(valueParameter, memberType)),
                    entityParameter,
                    valueParameter)
                .Compile();
            return new Accessors(getter, setter);
        }

        public readonly record struct Item(INavigationBase Navigation, object? Value);
        public sealed record Snapshot(EntityEntry Entry, Item[] Values, int Count, bool HasNullNavigations);
        private readonly record struct Navigable(INavigationBase Navigation, Accessors Accessors);
        private readonly record struct Accessors(Func<object, object?>? Getter, Action<object, object?>? Setter);
    }
}
