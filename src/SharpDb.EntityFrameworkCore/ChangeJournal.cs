using System.Buffers;
using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace SharpDb.EntityFrameworkCore;

internal sealed class ChangeJournal : IChangeJournal
{
    private readonly DbContext _db;
    private readonly HashSet<object> _tracked = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<IOperation> _ops = [];

    private bool _stopped = true;
    private bool _restored;

    public ChangeJournal(DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db, nameof(db));
        _db = db;

        // Capture existing tracked entities, otherwise they would be missed
        // I might improve this later on, but for now this should be sufficient.
        foreach (var entry in _db.ChangeTracker.Entries())
        {
            if (_tracked.Add(entry.Entity))
            {
                _ops.Push(new StateRestoreOperation(entry, entry.State));
                _ops.Push(entry.Entity is INotifyPropertyChanging and INotifyPropertyChanged
                    ? new PropertyRestoreOperation(entry)
                    : new SnapshotRestoreOperation(entry));
            }
        }
    }

    public void Start()
    {
        _stopped = false;
        _db.ChangeTracker.Tracked += OnEntityTracked;
        _db.ChangeTracker.StateChanged += OnEntityStateChanged;
    }

    public void Stop()
    {
        if (!_stopped)
        {
            _stopped = true;
            _db.ChangeTracker.StateChanged -= OnEntityStateChanged;
            _db.ChangeTracker.Tracked -= OnEntityTracked;
        }
    }

    public void Restore()
    {
        if (!_restored)
        {
            Stop();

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
                while (_ops.Count > 0)
                {
                    IOperation op = _ops.Pop();
                    switch (op)
                    {
                        case SnapshotRestoreOperation { NavigationSnapshot: { } snapshot }:
                            AddSnapshot(ref snapshots, ref snapshotCount, snapshot);
                            break;
                        case PropertyRestoreOperation { NavigationSnapshot: { } snapshot }:
                            AddSnapshot(ref snapshots, ref snapshotCount, snapshot);
                            break;
                    }
                    op.Undo(_db);
                }
                _tracked.Clear();

                // Navigation restore must happen after all other undos,
                // otherwise EF Core fixup may clobber the restored values.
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
            _restored = true;
        }
    }

    private void OnEntityTracked(object? sender, EntityTrackedEventArgs e)
    {
        var entry = e.Entry;
        if (_tracked.Add(entry.Entity))
        {
            _ops.Push(new DetachOperation(entry));
            _ops.Push(entry.Entity is INotifyPropertyChanging and INotifyPropertyChanged
                ? new PropertyRestoreOperation(entry)
                : new SnapshotRestoreOperation(entry));
        }
    }

    private void OnEntityStateChanged(object? sender, EntityStateChangedEventArgs e)
    {
        var entry = e.Entry;
        _ops.Push(new StateRestoreOperation(entry, e.OldState));
        if (_tracked.Add(entry.Entity))
        {
            _ops.Push(entry.Entity is INotifyPropertyChanging and INotifyPropertyChanged
                ? new PropertyRestoreOperation(entry)
                : new SnapshotRestoreOperation(entry));
        }
    }

    /// <summary>
    /// Operations that can be undone.
    /// </summary>
    private interface IOperation
    {
        void Undo(DbContext context);
    }

    private sealed class DetachOperation(EntityEntry entry) : IOperation
    {
        public void Undo(DbContext context)
        {
            entry.State = EntityState.Detached;
        }
    }

    private sealed class StateRestoreOperation(EntityEntry entry, EntityState previousState) : IOperation
    {
        public void Undo(DbContext context)
        {
            entry.State = previousState;
        }
    }

    private sealed class SnapshotRestoreOperation : IOperation
    {
        private readonly EntityEntry _entry;
        private readonly PropertyValues _currentValues;
        private readonly PropertyValues _snapshot;
        private readonly PropertyValues? _originalSnapshot;

        public SnapshotRestoreOperation(EntityEntry entry)
        {
            _entry = entry;
            _currentValues = entry.CurrentValues;
            _snapshot = entry.CurrentValues.Clone();
            _originalSnapshot = HasDistinctOriginals(entry) ? entry.OriginalValues.Clone() : null;

            // Keys, foreign keys and generated values holding temporary values must be reset
            foreach (IProperty property in GeneratedValues.GetProperties(entry.Metadata))
            {
                _snapshot[property.Name] = GeneratedValues.GetRestoreValue(entry, property);
            }

            NavigationSnapshot = Navigations.Capture(entry);
        }

        public Navigations.Snapshot? NavigationSnapshot { get; }

        public void Undo(DbContext context)
        {
            // Original values are restored too: a later state restore (e.g. to Unchanged)
            // copies original values over current ones, which would undo this restore.
            _entry.OriginalValues.SetValues(_originalSnapshot ?? _snapshot);
            _currentValues.SetValues(_snapshot);
        }
    }

    private sealed class PropertyRestoreOperation : IOperation
    {
        private readonly EntityEntry _entry;
        private readonly object _source;
        private readonly PropertyValues _currentValues;
        private Dictionary<string, (bool IsChanged, object? Value, object? Original)>? _changedValues;

        public PropertyRestoreOperation(EntityEntry entry)
        {
            _entry = entry;
            _source = entry.Entity;
            _currentValues = entry.CurrentValues;

            // Keys, foreign keys and generated values are written by EF without raising property
            // notifications, so they are captured up front and always restored.
            foreach (IProperty property in GeneratedValues.GetProperties(entry.Metadata))
            {
                object? value = GeneratedValues.GetRestoreValue(entry, property);
                (_changedValues ??= [])[property.Name] = (true, value, OriginalOf(entry, property.Name, value));
            }

            NavigationSnapshot = Navigations.Capture(entry);
            ((INotifyPropertyChanging)_source).PropertyChanging += OnPropertyChanging;
            ((INotifyPropertyChanged)_source).PropertyChanged += OnPropertyChanged;
        }

        public Navigations.Snapshot? NavigationSnapshot { get; }

        public void Undo(DbContext context)
        {
            ((INotifyPropertyChanged)_source).PropertyChanged -= OnPropertyChanged;
            ((INotifyPropertyChanging)_source).PropertyChanging -= OnPropertyChanging;
            if (_changedValues is not null)
            {
                foreach (var (propertyName, data) in _changedValues)
                {
                    if (data.IsChanged)
                    {
                        _entry.OriginalValues[propertyName] = data.Original;
                        _currentValues[propertyName] = data.Value;
                    }
                }
            }
        }

        private void OnPropertyChanging(object? sender, PropertyChangingEventArgs e)
        {
            string? propertyName = e.PropertyName;
            if (!string.IsNullOrWhiteSpace(propertyName))
            {
                if (_changedValues is not null)
                {
                    ref var changedValue = ref CollectionsMarshal.GetValueRefOrNullRef(_changedValues, propertyName);
                    if (Unsafe.IsNullRef(ref changedValue))
                    {
                        object? value = _currentValues[propertyName];
                        changedValue = (false, value, OriginalOf(_entry, propertyName, value));
                    }
                    return;
                }
                object? current = _currentValues[propertyName];
                _changedValues = new() { [propertyName] = (false, current, OriginalOf(_entry, propertyName, current)) };
            }
        }

        private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            string? propertyName = e.PropertyName;
            if (!string.IsNullOrWhiteSpace(propertyName))
            {
                ref var changedValue = ref CollectionsMarshal.GetValueRefOrNullRef(_changedValues!, propertyName);
                if (!Unsafe.IsNullRef(ref changedValue))
                {
                    changedValue = (true, changedValue.Value, changedValue.Original);
                }
            }
        }
    }

    // Original values only differ from current ones for Modified/Deleted entities; otherwise the
    // current value is the original, so nothing extra needs to be captured.
    private static bool HasDistinctOriginals(in EntityEntry entry)
        => entry.State is EntityState.Modified or EntityState.Deleted;

    private static object? OriginalOf(in EntityEntry entry, string propertyName, object? current)
        => HasDistinctOriginals(entry) ? entry.OriginalValues[propertyName] : current;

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
