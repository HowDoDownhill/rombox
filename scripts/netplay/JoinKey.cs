using System;
using System.Security.Cryptography;
using System.Text;

// Asking a friend to be let into their lobby, over notes that every account on the server can read.
//
// The host's note carries a public key made for this lobby. A guest's note carries a request: an id, the
// lobby it is for and a public key made for this request. When the host lets them in, the host's note carries
// the join code sealed with a key only those two can work out. The private keys never leave memory, so a
// note that stays behind on the server gives nothing away.
//
// The host is asked about the name the server gives as the author of the note. Someone who copies another
// player's request gets an answer that only that player can read.
public sealed class JoinKey : IDisposable
{
    private const int NonceLength = 12;
    private const int TagLength = 16;
    private const int SealedTextLength = 64;
    public const int LongestKey = 200;
    public const int LongestSealed = 200;

    private readonly ECDiffieHellman own = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);

    public string PublicKey => Convert.ToBase64String(own.ExportSubjectPublicKeyInfo());

    // Names a lobby by its key.
    public static string LobbyIdFor(string publicKey) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(publicKey)))[..16];

    public static string NewRequestId() => Convert.ToHexString(RandomNumberGenerator.GetBytes(8));

    // context is the same on both sides and different for every request.
    public string Seal(string joinCode, string theirPublicKey, string context)
    {
        byte[] text = Encoding.UTF8.GetBytes(joinCode);

        if (text.Length >= SealedTextLength)
        {
            throw new ArgumentException("the join code is too long", nameof(joinCode));
        }

        // Always the same length, so the note doesn't show how long the code is.
        byte[] padded = new byte[SealedTextLength];
        padded[0] = (byte)text.Length;
        text.CopyTo(padded, 1);

        byte[] packet = new byte[NonceLength + TagLength + SealedTextLength];
        RandomNumberGenerator.Fill(packet.AsSpan(0, NonceLength));
        using var cipher = new AesGcm(SharedKey(theirPublicKey, context), TagLength);
        cipher.Encrypt(packet.AsSpan(0, NonceLength), padded, packet.AsSpan(NonceLength + TagLength), packet.AsSpan(NonceLength, TagLength), Encoding.UTF8.GetBytes(context));
        return Convert.ToBase64String(packet);
    }

    // Null when it wasn't sealed for this key and context, or was changed on the way.
    public string Open(string sealedCode, string theirPublicKey, string context)
    {
        try
        {
            byte[] packet = Convert.FromBase64String(sealedCode ?? "");

            if (packet.Length != NonceLength + TagLength + SealedTextLength)
            {
                return null;
            }

            byte[] padded = new byte[SealedTextLength];
            using var cipher = new AesGcm(SharedKey(theirPublicKey, context), TagLength);
            cipher.Decrypt(packet.AsSpan(0, NonceLength), packet.AsSpan(NonceLength + TagLength), packet.AsSpan(NonceLength, TagLength), padded, Encoding.UTF8.GetBytes(context));
            return padded[0] < SealedTextLength ? Encoding.UTF8.GetString(padded, 1, padded[0]) : null;
        }

        catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    public static string ContextFor(string requestId, string hostKey, string guestKey) => string.Join("\n", "rombox-join-1", requestId, hostKey, guestKey);

    private byte[] SharedKey(string theirPublicKey, string context)
    {
        if (theirPublicKey == null || theirPublicKey.Length > LongestKey)
        {
            throw new ArgumentException("the key has the wrong length", nameof(theirPublicKey));
        }

        using ECDiffieHellman theirs = ECDiffieHellman.Create();
        theirs.ImportSubjectPublicKeyInfo(Convert.FromBase64String(theirPublicKey), out _);

        if (theirs.KeySize != own.KeySize)
        {
            throw new CryptographicException("the key is of another kind");
        }

        return own.DeriveKeyFromHash(theirs.PublicKey, HashAlgorithmName.SHA256, null, Encoding.UTF8.GetBytes(context));
    }

    public void Dispose() => own.Dispose();
}
