using System.Security.Cryptography;

namespace Janus.CardSecurity;

/// <summary>
/// AES-CMAC (RFC 4493) sur une clé AES-128. Sert à l'authentification de la carte, au sceau de
/// transaction et à la diversification des clés (AN10922), comme sur DESFire EV3 et SAM AV3.
/// </summary>
public static class AesCmac
{
    /// <summary>Taille d'un bloc AES et d'un CMAC complet, en octets.</summary>
    public const int BlockSize = 16;

    private const byte Rb = 0x87;

    /// <summary>Calcule le CMAC complet (16 octets) d'un message quelconque.</summary>
    /// <param name="key">Clé AES-128 (16 octets).</param>
    /// <param name="message">Message, éventuellement vide.</param>
    public static byte[] Compute(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        var complete = message.Length > 0 && message.Length % BlockSize == 0;
        var blockCount = Math.Max(1, (message.Length + BlockSize - 1) / BlockSize);
        var buffer = new byte[blockCount * BlockSize];
        message.CopyTo(buffer);
        if (!complete)
            buffer[message.Length] = 0x80;
        return ComputeBlocks(key, buffer, useK2: !complete);
    }

    /// <summary>
    /// CMAC d'un message déjà aligné sur des blocs, en choisissant la sous-clé du dernier bloc :
    /// K2 si le message a été complété par l'appelant (0x80 puis des zéros), K1 sinon.
    /// Utilisé par la diversification AN10922, qui complète toujours à 32 octets.
    /// </summary>
    internal static byte[] ComputeBlocks(ReadOnlySpan<byte> key, ReadOnlySpan<byte> alignedMessage, bool useK2)
    {
        if (key.Length != BlockSize)
            throw new ArgumentException("AES-CMAC requires a 128-bit key.", nameof(key));
        if (alignedMessage.Length == 0 || alignedMessage.Length % BlockSize != 0)
            throw new ArgumentException("Message must be a non-empty multiple of the block size.", nameof(alignedMessage));

        using var aes = Aes.Create();
        aes.Key = key.ToArray();
        var zeroIv = new byte[BlockSize];

        // L = AES(K, 0^128) : un bloc chiffré en CBC avec IV nul équivaut à AES sur ce bloc.
        var l = aes.EncryptCbc(new byte[BlockSize], zeroIv, PaddingMode.None);
        var k1 = ShiftLeftWithRb(l);
        var subkey = useK2 ? ShiftLeftWithRb(k1) : k1;

        var data = alignedMessage.ToArray();
        var lastBlock = data.AsSpan(data.Length - BlockSize);
        for (var i = 0; i < BlockSize; i++)
            lastBlock[i] ^= subkey[i];

        var encrypted = aes.EncryptCbc(data, zeroIv, PaddingMode.None);
        return encrypted[^BlockSize..];
    }

    private static byte[] ShiftLeftWithRb(byte[] input)
    {
        var output = new byte[BlockSize];
        var carry = 0;
        for (var i = BlockSize - 1; i >= 0; i--)
        {
            output[i] = (byte)((input[i] << 1) | carry);
            carry = (input[i] & 0x80) != 0 ? 1 : 0;
        }
        if ((input[0] & 0x80) != 0)
            output[BlockSize - 1] ^= Rb;
        return output;
    }
}
