using System.Threading.Tasks;

namespace WifiSwitcher.Services;

public sealed class NoopAutoStartService : IAutoStartService
{
    public bool IsSupported => false;

    public Task<bool> IsEnabledAsync() => Task.FromResult(false);

    public Task SetEnabledAsync(bool enabled) => Task.CompletedTask;
}