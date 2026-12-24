using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using EnterprisePKI.Shared.Models;
using Microsoft.Extensions.Logging;

namespace EnterprisePKI.Collector.Services
{
    public class ReportingService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<ReportingService> _logger;
        private static readonly JsonSerializerOptions s_jsonOptions = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        public ReportingService(HttpClient httpClient, ILogger<ReportingService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        public async Task SendHeartbeatAsync()
        {
            try
            {
                using var response = await _httpClient.PostAsync("api/agent/heartbeat", null);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError("The Portal refused the heartbeat. Status: {Status}", response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while sending the heartbeat.");
            }
        }

        public async Task ReportDiscoveryAsync(DiscoveryReport report)
        {
            try
            {
                _logger.LogInformation("Reporting {Count} discovered certificates to Portal",
                    report.Certificates.Count);

                // Log full JSON payload before POSTing for local debugging
                string payload = JsonSerializer.Serialize(report, s_jsonOptions);
                _logger.LogInformation("Discovery payload: {Payload}", payload);

                var response = await _httpClient.PostAsJsonAsync("api/agent/discovery", report);
                
                if (response.IsSuccessStatusCode)
                {
                    _logger.LogInformation("Discovery report submitted successfully.");
                }
                else
                {
                    _logger.LogError("Failed to submit discovery report. Status: {Status}", response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while reporting discovery findings.");
            }
        }

        public async Task<Guid?> SubmitRequestAsync(CertificateRequest request)
        {
            try
            {
                _logger.LogInformation("Submitting certificate request for {CN} to Portal", request.Requester);
                
                var response = await _httpClient.PostAsJsonAsync("api/certificates/request", request);
                
                if (response.IsSuccessStatusCode)
                {
                    var result = await response.Content.ReadFromJsonAsync<RequestResponse>();
                    _logger.LogInformation("Certificate request submitted successfully. ID: {Id}", result?.RequestId);
                    return result?.RequestId;
                }
                else
                {
                    _logger.LogError("Failed to submit certificate request. Status: {Status}", response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while submitting certificate request.");
            }
            return null;
        }

        public async Task<IEnumerable<DeploymentJob>> GetPendingJobsAsync()
        {
            try
            {
                var response = await _httpClient.GetAsync("api/agent/jobs");
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadFromJsonAsync<IEnumerable<DeploymentJob>>() ?? new List<DeploymentJob>();
                }

                _logger.LogError("The Portal refused the request for deployment jobs. Status: {Status}", response.StatusCode);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while fetching deployment jobs.");
            }
            return new List<DeploymentJob>();
        }

        public async Task UpdateJobStatusAsync(Guid jobId, string status, string? error = null)
        {
            try
            {
                var update = new { Status = status, ErrorMessage = error };
                using var response = await _httpClient.PostAsJsonAsync($"api/agent/jobs/{jobId}/status", update);
                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError("The Portal refused status {JobStatus} for job {JobId}. Status: {Status}", status, jobId, response.StatusCode);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error while updating job status.");
            }
        }

        private class RequestResponse
        {
            public Guid RequestId { get; set; }
        }
    }
}
