using System.Formats.Asn1;
using EnterprisePKI.Collector.Services;
using FluentAssertions;

namespace Collector.Tests;

public class WindowsStoreFormatTests
{
    private static byte[] Property(int id, byte[] value) =>
        [.. BitConverter.GetBytes(id), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(value.Length), .. value];

    [Fact]
    public void ReadCertificate_FindsTheCertificateAmongOtherProperties()
    {
        using var certificate = TestCertificates.SelfSigned("blob.test");
        byte[] blob = [.. Property(3, new byte[20]), .. Property(11, [1, 2, 3]), .. Property(32, certificate.RawData)];

        using var read = WindowsStoreFormat.ReadCertificate(blob);

        read!.Thumbprint.Should().Be(certificate.Thumbprint);
    }

    [Fact]
    public void ReadCertificate_DamagedData_ReturnsNull()
    {
        WindowsStoreFormat.ReadCertificate([]).Should().BeNull();
        WindowsStoreFormat.ReadCertificate([1, 2, 3]).Should().BeNull();
        WindowsStoreFormat.ReadCertificate([.. BitConverter.GetBytes(32), .. BitConverter.GetBytes(1), .. BitConverter.GetBytes(int.MaxValue), 0]).Should().BeNull();
        WindowsStoreFormat.ReadCertificate(Property(32, [1, 2, 3])).Should().BeNull();
    }

    [Fact]
    public void ReadTrustList_ReturnsTheThumbprintOfEveryListedRoot()
    {
        byte[] first = [.. Enumerable.Repeat((byte)0xAB, 20)], second = [.. Enumerable.Repeat((byte)0x01, 20)];

        WindowsStoreFormat.ReadTrustList(TrustList(first, second))
            .Should().BeEquivalentTo(Convert.ToHexString(first), Convert.ToHexString(second));
    }

    // A PKCS #7 message holding a certificate trust list, as in the AuthRoot\AutoUpdate registry key.
    private static byte[] TrustList(params byte[][] thumbprints)
    {
        var context0 = new Asn1Tag(TagClass.ContextSpecific, 0);
        var writer = new AsnWriter(AsnEncodingRules.DER);
        using (writer.PushSequence())
        {
            writer.WriteObjectIdentifier("1.2.840.113549.1.7.2");
            using (writer.PushSequence(context0))
            using (writer.PushSequence())
            {
                writer.WriteInteger(1);
                using (writer.PushSetOf()) { }
                using (writer.PushSequence())
                {
                    writer.WriteObjectIdentifier("1.3.6.1.4.1.311.10.1");
                    using (writer.PushSequence(context0))
                    using (writer.PushSequence())
                    {
                        using (writer.PushSequence()) writer.WriteObjectIdentifier("1.3.6.1.4.1.311.10.3.9");
                        writer.WriteOctetString([9, 9]);
                        writer.WriteInteger(7);
                        writer.WriteUtcTime(DateTimeOffset.UtcNow);
                        using (writer.PushSequence()) writer.WriteObjectIdentifier("1.3.14.3.2.26");
                        using (writer.PushSequence())
                            foreach (var thumbprint in thumbprints)
                                using (writer.PushSequence())
                                {
                                    writer.WriteOctetString(thumbprint);
                                    using (writer.PushSetOf()) { }
                                }
                    }
                }
            }
        }
        return writer.Encode();
    }
}
