// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Linq;
using System.Text;
using Org.BouncyCastle.Asn1.Nist;
using Org.BouncyCastle.Asn1.X9;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Agreement;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Macs;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace Orpheon.Xbox
{
    /// <summary>Port of app.myspoti.pass.PassCrypto (ECDH P-256, HKDF-SHA256, AES-256-GCM).</summary>
    internal sealed class PassKeyPair
    {
        public PassKeyPair(AsymmetricCipherKeyPair pair)
        {
            Pair = pair;
            PublicSpki = SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(pair.Public).GetDerEncoded();
        }

        public AsymmetricCipherKeyPair Pair { get; }
        public byte[] PublicSpki { get; }
    }

    internal static class PassCrypto
    {
        private static readonly SecureRandom Random = new SecureRandom();
        private static readonly X9ECParameters Curve = NistNamedCurves.GetByName("P-256");
        private static readonly ECDomainParameters Domain = new ECDomainParameters(Curve.Curve, Curve.G, Curve.N, Curve.H);
        private const string Info = "orpheon-pass-v1";

        public sealed class SealedBox
        {
            public SealedBox(byte[] senderKey, byte[] nonce, byte[] box)
            {
                SenderKey = senderKey;
                Nonce = nonce;
                Box = box;
            }

            public byte[] SenderKey { get; }
            public byte[] Nonce { get; }
            public byte[] Box { get; }
        }

        public static PassKeyPair KeyPair()
        {
            var gen = new ECKeyPairGenerator();
            gen.Init(new ECKeyGenerationParameters(Domain, Random));
            return new PassKeyPair(gen.GenerateKeyPair());
        }

        public static byte[] RandomBytes(int n)
        {
            var bytes = new byte[n];
            Random.NextBytes(bytes);
            return bytes;
        }

        public static byte[] Open(PassKeyPair mine, byte[] token, SealedBox sealedBox)
        {
            var theirs = PublicKeyFactory.CreateKey(sealedBox.SenderKey);
            var agreement = new ECDHBasicAgreement();
            agreement.Init(mine.Pair.Private);
            var shared = agreement.CalculateAgreement(theirs).ToByteArrayUnsigned();
            // Java KeyAgreement truncates/pads to field size; match via padded 32-byte secret when needed.
            if (shared.Length < 32)
            {
                var padded = new byte[32];
                Buffer.BlockCopy(shared, 0, padded, 32 - shared.Length, shared.Length);
                shared = padded;
            }
            else if (shared.Length > 32)
            {
                shared = shared.Skip(shared.Length - 32).ToArray();
            }

            var key = Derive(shared, token);
            return AesGcmOpen(key, sealedBox.Nonce, sealedBox.Box, token);
        }

        private static byte[] Derive(byte[] shared, byte[] token)
        {
            var prk = Hmac(token, shared);
            return Hmac(prk, Encoding.UTF8.GetBytes(Info).Concat(new byte[] { 1 }).ToArray()).Take(32).ToArray();
        }

        private static byte[] Hmac(byte[] key, byte[] data)
        {
            var hmac = new HMac(new Sha256Digest());
            hmac.Init(new KeyParameter(key));
            hmac.BlockUpdate(data, 0, data.Length);
            var outBytes = new byte[hmac.GetMacSize()];
            hmac.DoFinal(outBytes, 0);
            return outBytes;
        }

        private static byte[] AesGcmOpen(byte[] key, byte[] nonce, byte[] box, byte[] aad)
        {
            var cipher = new GcmBlockCipher(new AesEngine());
            cipher.Init(false, new AeadParameters(new KeyParameter(key), 128, nonce, aad));
            var plain = new byte[cipher.GetOutputSize(box.Length)];
            var len = cipher.ProcessBytes(box, 0, box.Length, plain, 0);
            len += cipher.DoFinal(plain, len);
            if (len == plain.Length)
                return plain;
            return plain.Take(len).ToArray();
        }
    }
}
