using System.Threading.Tasks;
using EnterprisePKI.Shared.Models;

namespace EnterprisePKI.Collector.Services
{
    public interface IDiscoveryService
    {
        Task<DiscoveryReport> DiscoverCertificatesAsync();
    }
}
