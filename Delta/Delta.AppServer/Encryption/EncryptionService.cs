using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Delta.AppServer.Core.Security;
using Microsoft.EntityFrameworkCore;

namespace Delta.AppServer.Encryption;

public class EncryptionService(DeltaContext context)
{
    public async Task AddEncryptionKey(CreateEncryptionKeyRequest request)
    {
        if (request.KeyLength != 256)
        {
            return;
        }

        var name = request.Name;

        await using var trx = await context.Database.BeginTransactionAsync();
        if (await context.EncryptionKey.AnyAsync(k => k.Name == name))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        var value = RandomNumberGenerator.GetBytes(request.KeyLength / 8).ToHexString();
        var encryptionKey = new EncryptionKey
        {
            Name = name,
            Value = value,
            Enabled = request.Enabled,
            Optimized = request.Optimized
        };
        await context.AddAsync(encryptionKey);
        await context.SaveChangesAsync();
        await trx.CommitAsync();
    }

    public async Task<IEnumerable<EncryptionKeyView>> GetEncryptionKeys()
    {
        var q = from k in context.EncryptionKey
            select new EncryptionKeyView(k.Id, k.Name, k.Enabled, k.Optimized,
                k.Buckets.Count, k.Buckets.Sum(b => b.Assets.Count));

        return await q.ToListAsync();
    }

    public byte[]? Encrypt(EncryptionKey encryptionKey, byte[] plainData)
    {
        if (!encryptionKey.Enabled)
        {
            return null;
        }

        var nonce = new byte[AesGcm.NonceByteSizes.MaxSize];
        RandomNumberGenerator.Fill(nonce);
        var cipherData = new byte[plainData.Length];
        var tag = new byte[AesGcm.TagByteSizes.MaxSize];
        var key = GetKey(encryptionKey);
        if (key == null)
        {
            return null;
        }

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, plainData, cipherData, tag);
        return nonce.Concat(cipherData).Concat(tag).ToArray();
    }

    public byte[]? Decrypt(EncryptionKey encryptionKey, byte[] cipherData)
    {
        if (!encryptionKey.Enabled)
        {
            return null;
        }

        var nonce = new ArraySegment<byte>(cipherData, 0, AesGcm.NonceByteSizes.MaxSize);
        var dataLength = cipherData.Length - AesGcm.NonceByteSizes.MaxSize - AesGcm.TagByteSizes.MaxSize;
        var data = new ArraySegment<byte>(cipherData, AesGcm.NonceByteSizes.MaxSize, dataLength);
        var tag = new ArraySegment<byte>(cipherData,
            AesGcm.NonceByteSizes.MaxSize + dataLength, AesGcm.TagByteSizes.MaxSize);
        var plainText = new byte[data.Count];

        var key = GetKey(encryptionKey);
        if (key == null)
        {
            return null;
        }

        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, data, tag, plainText);

        return plainText;
    }

    public async Task<EncryptionKeyView?> GetEncryptionKey(long id)
    {
        var q = from k in context.EncryptionKey
            where k.Id == id
            select new EncryptionKeyView(k.Id, k.Name, k.Enabled, k.Optimized,
                k.Buckets.Count, k.Buckets.Sum(b => b.Assets.Count));

        return await q.FirstOrDefaultAsync();
    }

    private static byte[]? GetKey(EncryptionKey key)
    {
        if (key.Value == null)
        {
            return null;
        }

        var keyBytes = new byte[key.Value.Length / 2];
        for (var i = 0; i < keyBytes.Length; i++)
        {
            keyBytes[i] = Convert.ToByte(key.Value.Substring(i * 2, 2), 16);
        }

        return keyBytes;
    }

    public async Task EnableKey(long encryptionKeyId)
    {
        var key = await context.EncryptionKey.FindAsync(encryptionKeyId);
        if (key == null)
        {
            return;
        }

        key.Enabled = true;
        await context.SaveChangesAsync();
    }

    public async Task DeleteEncryptionKey(long id)
    {
        var key = await context.EncryptionKey.FindAsync(id);
        if (key == null)
        {
            return;
        }

        context.Remove(key);
        await context.SaveChangesAsync();
    }

    public async Task UpdateEncryptionKey(long id, UpdateEncryptionKeyRequest updateEncryptionKeyRequest)
    {
        var key = await context.EncryptionKey.FindAsync(id);
        if (key == null)
        {
            return;
        }

        key.Name = updateEncryptionKeyRequest.Name;
        key.Enabled = updateEncryptionKeyRequest.Enabled;
        key.Optimized = updateEncryptionKeyRequest.Optimized;
        await context.SaveChangesAsync();
    }
}