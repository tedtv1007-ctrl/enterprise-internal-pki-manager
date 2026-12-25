using System.Runtime.Versioning;
using System.Security;
using EnterprisePKI.Shared.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace EnterprisePKI.Collector.Services;

/// <summary>
/// Reads the certificate stores where Windows keeps them. The normal store API merges all sources into one list,
/// so it cannot tell a certificate from Group Policy from one that somebody added, and it only shows the current user.
/// </summary>
internal sealed class WindowsCertificateStores(ILogger<WindowsCertificateStores> logger)
{
    private const string Certificates = @"Microsoft\SystemCertificates";
    private const string PublishedInAd = @"SOFTWARE\Microsoft\EnterpriseCertificates";
    private const string ProfileList = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList";

    private readonly List<StoredCertificate> _found = [];
    private readonly List<string> _scanned = [];
    private readonly HashSet<string> _publicRoots = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeDirectoryCas = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Use an instance for one scan only.</summary>
    [SupportedOSPlatform("windows")]
    public StoreScan Read()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

        Scan("LocalMachine/My",
            () => ReadKey(machine, $@"SOFTWARE\{Certificates}\MY", CertificateSources.Local));
        Scan("LocalMachine/Root",
            () => ReadKey(machine, $@"SOFTWARE\{Certificates}\ROOT", CertificateSources.Local),
            () => ReadKey(machine, $@"SOFTWARE\{Certificates}\AuthRoot", CertificateSources.MicrosoftUpdate),
            // Meant for Microsoft's test and preview roots, but Windows trusts whatever is in them.
            () => ReadKey(machine, $@"SOFTWARE\{Certificates}\TestSignRoot", CertificateSources.Local),
            () => ReadKey(machine, $@"SOFTWARE\{Certificates}\FlightRoot", CertificateSources.Local),
            () => ReadKey(machine, $@"SOFTWARE\Policies\{Certificates}\Root", CertificateSources.GroupPolicy),
            () => ReadKey(machine, $@"{PublishedInAd}\Root", CertificateSources.ActiveDirectory));
        Scan("LocalMachine/CA",
            () => ReadKey(machine, $@"SOFTWARE\{Certificates}\CA", CertificateSources.Local),
            () => ReadKey(machine, $@"SOFTWARE\Policies\{Certificates}\CA", CertificateSources.GroupPolicy),
            () => ReadKey(machine, $@"{PublishedInAd}\CA", CertificateSources.ActiveDirectory));

        foreach (var (sid, folder) in FindUsers(machine)) ReadUser(sid, folder);

        ReadPublicRoots(machine);
        ReadActiveDirectoryCas(machine);
        return new StoreScan(_found, _scanned, _publicRoots, _activeDirectoryCas);
    }

    /// <summary>Counts a store as scanned only if every part of it could be read, so that nothing looks removed by mistake.</summary>
    private void Scan(string store, params Func<IEnumerable<(byte[] Blob, string Source)>>[] parts)
    {
        try
        {
            foreach (var (blob, source) in parts.SelectMany(read => read()).ToList())
            {
                if (WindowsStoreFormat.ReadCertificate(blob) is { } certificate) _found.Add(new(certificate, store, source));
                else logger.LogWarning("A certificate in {Store} could not be read", store);
            }

            _scanned.Add(store);
        }
        catch (Exception ex) when (ex is IOException or SecurityException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Certificate store {Store} could not be read", store);
        }
    }

    [SupportedOSPlatform("windows")]
    private static List<(byte[], string)> ReadKey(RegistryKey hive, string path, string source)
    {
        var blobs = new List<(byte[], string)>();
        using var certificates = hive.OpenSubKey($@"{path}\Certificates");
        foreach (var name in certificates?.GetSubKeyNames() ?? [])
        {
            using var certificate = certificates!.OpenSubKey(name);
            if (certificate?.GetValue("Blob") is byte[] blob) blobs.Add((blob, source));
        }

        return blobs;
    }

    [SupportedOSPlatform("windows")]
    private static List<(string Sid, string Folder)> FindUsers(RegistryKey machine)
    {
        var users = new List<(string, string)>();
        using var profiles = machine.OpenSubKey(ProfileList);
        foreach (var sid in profiles?.GetSubKeyNames() ?? [])
        {
            // Local and domain accounts, then Entra ID accounts. Others belong to Windows itself.
            if (!sid.StartsWith("S-1-5-21-", StringComparison.Ordinal) && !sid.StartsWith("S-1-12-1-", StringComparison.Ordinal)) continue;

            using var profile = profiles!.OpenSubKey(sid);
            if (profile?.GetValue("ProfileImagePath") is string folder) users.Add((sid, folder));
        }

        return users;
    }

    [SupportedOSPlatform("windows")]
    private void ReadUser(string sid, string folder)
    {
        var user = $"User:{Path.GetFileName(folder)}";

        // Personal certificates are files in the profile, so they are readable even while the user is logged off.
        Scan($"{user}/My", () => ReadFolder(Path.Combine(folder, "AppData", "Roaming", Certificates, "My", "Certificates")));

        // The rest is in the user's part of the registry, which is only loaded while the user is logged on.
        using var hive = Registry.Users.OpenSubKey(sid);
        if (hive is null) return;

        foreach (var store in new[] { "Root", "CA" })
        {
            Scan($"{user}/{store}",
                () => ReadKey(hive, $@"Software\{Certificates}\{store}", CertificateSources.Local),
                () => ReadKey(hive, $@"Software\Policies\{Certificates}\{store}", CertificateSources.GroupPolicy));
        }
    }

    private static List<(byte[], string)> ReadFolder(string folder)
    {
        try
        {
            return [.. Directory.GetFiles(folder).Select(file => (File.ReadAllBytes(file), CertificateSources.Local))];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    [SupportedOSPlatform("windows")]
    private void ReadPublicRoots(RegistryKey machine)
    {
        _publicRoots.UnionWith(_found.Where(c => c.Source == CertificateSources.MicrosoftUpdate).Select(c => c.Certificate.Thumbprint));

        try
        {
            using var update = machine.OpenSubKey($@"SOFTWARE\{Certificates}\AuthRoot\AutoUpdate");
            if (update?.GetValue("EncodedCtl") is byte[] trustList)
            {
                _publicRoots.UnionWith(WindowsStoreFormat.ReadTrustList(trustList));
                return;
            }

            logger.LogWarning("This host has no copy of Microsoft's list of trusted roots, so some public CAs may be shown as unknown");
        }
        catch (Exception ex) when (ex is System.Formats.Asn1.AsnContentException or IOException or SecurityException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Microsoft's list of trusted roots could not be read, so some public CAs may be shown as unknown");
        }
    }

    [SupportedOSPlatform("windows")]
    private void ReadActiveDirectoryCas(RegistryKey machine)
    {
        _activeDirectoryCas.UnionWith(_found.Where(c => c.Source == CertificateSources.ActiveDirectory).Select(c => c.Certificate.Thumbprint));

        // CAs that may issue logon certificates. This is not a trust store, so it is not reported as one.
        using var ntAuth = machine.OpenSubKey($@"{PublishedInAd}\NTAuth\Certificates");
        _activeDirectoryCas.UnionWith(ntAuth?.GetSubKeyNames() ?? []);
    }
}
