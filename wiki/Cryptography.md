# Cryptography

Namespace: `SharpDb.Cryptography`

This package provides low-level helpers used by EF Core converters. The source explicitly warns: **do not use outside database projects**.

## Hash

`Hash` returns lowercase hexadecimal strings.

| Method | Algorithm |
|---|---|
| `ConvertToSha1(input[, encoding])` | SHA-1 |
| `ConvertToSha256(input[, encoding])` | SHA-256 |
| `ConvertToSha512(input[, encoding])` | SHA-512 |
| `ConvertToSha3_256(input[, encoding])` | SHA3-256 |
| `ConvertToSha3_512(input[, encoding])` | SHA3-512 |
| `ConvertToMd5(input[, encoding])` | MD5 |

Default encoding is UTF-8.

```csharp
string hash = Hash.ConvertToSha256("value");
```

## AesEncryption

`AesEncryption` provides deterministic AES-CBC encryption.

```csharp
byte[] encrypted = AesEncryption.DeterministicEncrypt(plainBytes, key);
byte[] plain = AesEncryption.Decrypt(encrypted, key);
```

Format:

- AES key: caller-provided `byte[]`.
- IV: first 16 bytes of `MD5(plaintext)`.
- Cipher mode: CBC.
- Padding: PKCS7.
- Output: 16-byte IV followed by ciphertext.

Because the IV is derived from plaintext, identical plaintext/key pairs produce identical ciphertext. This enables deterministic database lookups but is not semantically secure encryption.

`Decrypt` expects the IV prefix and throws `CryptographicException("Decryption failed", inner)` on padding/authentication failure.

## EF Core converters

See [EF Core Modeling, Interceptors, and Converters](EntityFrameworkCore-Modeling-Interceptors-Converters#converters).

Converters wrap `AesEncryption` and Base64 where needed:

- `PlaintextToBase64AesEncryptConverter`
- `Base64ToBase64AesEncryptConverter`
- `BinaryToBase64AesEncryptConverter`
- `BinaryToBinaryAesEncryptConverter<TModel,TProvider>`

## Security notes

- AES-CBC here has no authentication tag; ciphertext can be malleable.
- MD5 is used only to derive a deterministic IV, not as a password hash.
- Use strong, appropriately sized keys and protect them outside the database.
- Prefer modern authenticated encryption for new security-sensitive designs; these helpers are intended for database-column compatibility scenarios.
