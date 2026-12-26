using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace EnterprisePKI.Collector.Services;

/// <summary>Reads the formats Windows uses in the registry and in profile folders. Works on any system, so it can be tested anywhere.</summary>
internal static class WindowsStoreFormat
{
    private const int CertificateProperty = 32;
    private const string TrustListType = "1.3.6.1.4.1.311.10.1";

    /// <summary>Reads a stored certificate: a list of properties (id, encoding, length, value), one of which is the certificate.</summary>
    public static X509Certificate2? ReadCertificate(ReadOnlySpan<byte> blob)
    {
        while (blob.Length >= 12)
        {
            var id = BinaryPrimitives.ReadInt32LittleEndian(blob);
            var length = BinaryPrimitives.ReadInt32LittleEndian(blob[8..]);
            blob = blob[12..];
            if (length < 0 || length > blob.Length) return null;

            if (id == CertificateProperty)
            {
                try { return X509CertificateLoader.LoadCertificate(blob[..length]); }
                catch (CryptographicException) { return null; }
            }

            blob = blob[length..];
        }

        return null;
    }

    /// <summary>Reads the thumbprints from Microsoft's list of trusted roots (a PKCS #7 message with a certificate trust list).</summary>
    public static HashSet<string> ReadTrustList(byte[] encoded)
    {
        var context0 = new Asn1Tag(TagClass.ContextSpecific, 0);

        var message = new AsnReader(encoded, AsnEncodingRules.BER).ReadSequence();
        message.ReadObjectIdentifier();
        var signedData = message.ReadSequence(context0).ReadSequence();
        signedData.ReadInteger();
        signedData.ReadSetOf();
        var content = signedData.ReadSequence();
        if (content.ReadObjectIdentifier() != TrustListType) throw new AsnContentException("Not a certificate trust list.");

        var list = content.ReadSequence(context0).ReadSequence();
        if (list.PeekTag().HasSameClassAndValue(Asn1Tag.Integer)) list.ReadInteger(); // version
        list.ReadSequence(); // usage
        while (!list.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence)) list.ReadEncodedValue(); // identifier, number, dates
        list.ReadSequence(); // hash algorithm

        var thumbprints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var entries = list.ReadSequence();
        while (entries.HasData) thumbprints.Add(Convert.ToHexString(entries.ReadSequence().ReadOctetString()));
        return thumbprints;
    }
}
