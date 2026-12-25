using System.Net.Http.Json;
using EnterprisePKI.Shared.Models;

namespace Portal.UI.Client.Services
{
    public class PkiApiClient
    {
        private readonly HttpClient _http;

        public PkiApiClient(HttpClient http)
        {
            _http = http;
        }

        public async Task<DashboardStats?> GetStatsAsync()
        {
            return await _http.GetFromJsonAsync<DashboardStats>("api/Dashboard/stats");
        }

        public async Task<List<Certificate>> GetCertificatesAsync()
        {
            var res = await _http.GetFromJsonAsync<PaginatedResult<Certificate>>("api/Certificates");
            return res?.Items?.ToList() ?? new();
        }

        public async Task<PaginatedResult<InstalledCertificate>> GetInstalledCertificatesAsync(
            string? search = null, string? issuerType = null, string? installMethod = null, bool unrecognizedRoots = false, int page = 1, int pageSize = 20)
        {
            var url = $"api/installed-certificates?page={page}&pageSize={pageSize}";
            if (!string.IsNullOrWhiteSpace(search)) url += $"&search={Uri.EscapeDataString(search.Trim())}";
            if (issuerType is not null) url += $"&issuerType={issuerType}";
            if (installMethod is not null) url += $"&installMethod={installMethod}";
            if (unrecognizedRoots) url += "&unrecognizedRoots=true";
            return await _http.GetFromJsonAsync<PaginatedResult<InstalledCertificate>>(url) ?? new();
        }

        public async Task<List<Agent>> GetAgentsAsync()
        {
            var res = await _http.GetFromJsonAsync<PaginatedResult<Agent>>("api/Agents");
            return res?.Items?.ToList() ?? new();
        }

        public async Task<List<DeploymentJob>> GetDeploymentJobsAsync()
        {
            var res = await _http.GetFromJsonAsync<PaginatedResult<DeploymentJob>>("api/Deployments/jobs");
            return res?.Items?.ToList() ?? new();
        }

        /// <summary>Submits a CSR. Throws <see cref="HttpRequestException"/> if the Portal did not accept it.</summary>
        public async Task<CertificateRequestResult> RequestCertificateAsync(string requester, string csr, string templateName)
        {
            var response = await _http.PostAsJsonAsync("api/certificates/request",
                new CertificateRequest { Requester = requester, CSR = csr, TemplateName = templateName });
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<CertificateRequestResult>()
                ?? throw new HttpRequestException("The Portal returned an empty answer.");
        }
    }

    public class DashboardStats
    {
        public int TotalCertificates { get; set; }
        public int ExpiringSoon { get; set; }
        public int ActiveAgents { get; set; }
        public int PqcReadyCertificates { get; set; }
    }
}
