// CryptoService
using System;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Security;


namespace MeshVoidUI;

public class CryptoService
{
    private readonly ECDsa _identityKey;
    
    private const string NetworkPassword = "MeshVoid-v0-network-secret";
    private static readonly byte[] _networkKey = SHA256.HashData(Encoding.UTF8.GetBytes(NetworkPassword));
    public static byte[] GetNetworkKey() => _networkKey;
    private readonly X25519PrivateKeyParameters _myPrivateKey;
    private readonly X25519PublicKeyParameters _myPublicKey;
    private static readonly int[] PaddingSizes = { 64, 64, 128, 128, 256, 512, 1024, 2048};

    public CryptoService()
    {
        _identityKey = LoadOrCreateIdentityKey();
        
        var gen = new X25519KeyPairGenerator();
        gen.Init(new X25519KeyGenerationParameters(new SecureRandom()));

        var pair = gen.GenerateKeyPair();
        _myPrivateKey = (X25519PrivateKeyParameters)pair.Private;
        _myPublicKey = (X25519PublicKeyParameters)pair.Public;
    }

    private ECDsa LoadOrCreateIdentityKey()
    {
        string keyName = "MeshVoidIdentityKey_v1";
        CngKey? cngKey = null;

        try
        {
            cngKey = CngKey.Open(keyName);
            return new  ECDsaCng(cngKey);
        }
        catch (CryptographicException)
        {
            var creationParams = new CngKeyCreationParameters
            {
                ExportPolicy = CngExportPolicies.None,
                KeyUsage = CngKeyUsages.Signing,
                Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider
            };

            try
            {
                cngKey = CngKey.Create(CngAlgorithm.ECDsaP256, keyName, creationParams);
                
                return new  ECDsaCng(cngKey);
            }
            catch
            {
                Console.WriteLine("[Crypto] TPM/CNG недоступен, используется программный ключ.");
                
                return ECDsa.Create(ECCurve.NamedCurves.nistP256);
            }
            
        }

        return new ECDsaCng(cngKey);
    }

    public byte[] GetMyIdentityPublicKey()
    {
        return _identityKey.ExportSubjectPublicKeyInfo();
    }

    public byte[] SignData(byte[] data)
    {
        return _identityKey.SignData(data, HashAlgorithmName.SHA256);
    }

    public static bool VerifySignature(byte[] publicKeyBytes, byte[] data, byte[] signature)
    {
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(publicKeyBytes, out _);
            return ecdsa.VerifyData(data, signature, HashAlgorithmName.SHA256);
        }
        catch
        {
            return false;
        }
    }
    
    
    public byte[] GetMyPublicKey()
    {
        return _myPublicKey.GetEncoded();
    }

    public byte[] DeriveSharedSecret(byte[] otherPublicKey)
    {
        var otherPub = new X25519PublicKeyParameters(otherPublicKey, 0);

        var agreement = new X25519Agreement();
        agreement.Init(_myPrivateKey);

        byte[] secret = new byte[agreement.AgreementSize];
        agreement.CalculateAgreement(otherPub, secret, 0);

        return secret;
    }

    public byte[] DeriveAesKey(byte[] otherPublicKey)
    {
        byte[] secret = DeriveSharedSecret(otherPublicKey);
        return SHA256.HashData(secret);
    }

    public (byte[] ciphertext, byte[] nonce) EncryptAes(byte[] key, string plaintext)
    {
        byte[] messageBytes = Encoding.UTF8.GetBytes(plaintext);
        int totalNeeded = 4 + messageBytes.Length;

        int randomIndex = RandomNumberGenerator.GetInt32(PaddingSizes.Length);
        int target = PaddingSizes[randomIndex];

        while (target < totalNeeded)
        {
            randomIndex++;
            if (randomIndex >= PaddingSizes.Length)
                throw new ArgumentException($"Сообщение слишком длинное");
            target = PaddingSizes[randomIndex];
        }

        byte[] padded = new byte[target];
        Buffer.BlockCopy(BitConverter.GetBytes(messageBytes.Length), 0, padded, 0, 4);
        Buffer.BlockCopy(messageBytes, 0, padded, 4, messageBytes.Length);

        int remainStart = totalNeeded;
        int remainLen = target - remainStart;
        if (remainLen > 0)
            RandomNumberGenerator.Fill(padded.AsSpan(remainStart, remainLen));
        
        byte[] nonce = new byte[12];
        RandomNumberGenerator.Fill(nonce);
        
        byte[] ciphertext = new byte[target];
        byte[] tag = new byte[16];

        using var aes = new AesGcm(key, 16);
        aes.Encrypt(nonce, padded, ciphertext, tag);

        byte[] result = new byte[ciphertext.Length + tag.Length];
        Buffer.BlockCopy(ciphertext, 0, result, 0, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, result, ciphertext.Length, tag.Length);

        return (result, nonce);
    }

    public string DecryptAes(byte[] key, byte[] ciphertextWithTag, byte[] nonce)
    {
        if (ciphertextWithTag.Length < 16)
            throw new ArgumentException("Ciphertext слишком короткий");

        int ctLen = ciphertextWithTag.Length - 16;
        byte[] ciphertext = new byte[ctLen];
        byte[] tag = new byte[16];
        Buffer.BlockCopy(ciphertextWithTag, 0, ciphertext, 0, ctLen);
        Buffer.BlockCopy(ciphertextWithTag, ctLen, tag, 0, 16);

        byte[] padded = new byte[ctLen];

        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, ciphertext, tag, padded);
        
        int messageLength = BitConverter.ToInt32(padded, 0);

        if (messageLength < 0 || messageLength + 4 > padded.Length)
            throw new ArgumentException("Поврежден padding");

        return Encoding.UTF8.GetString(padded, 4, messageLength);
    }
    
}