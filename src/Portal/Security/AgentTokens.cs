using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;

namespace EnterprisePKI.Portal.Security;

/// <summary>Per-Collector bearer tokens. Tokens are random, so an unsalted hash is enough to store them safely.</summary>
public static class AgentTokens
{
    public const string HostClaim = "agent_host";

    // Lets other bearer tokens be refused without asking the database.
    private const string Prefix = "pka_";

    public static string Create() => Prefix + Base64UrlTextEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public static bool IsAgentToken(string token) => token.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
