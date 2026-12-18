using System.Threading.Tasks;

namespace WifiSwitcher.Services;

public interface IAutoStartService
{
    bool IsSupported { get; }

    Task<bool> IsEnabledAsync();

    Task SetEnabledAsync(bool enabled);
}