using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Material.Icons;

namespace AvaloniaTestDemo.Views;

public partial class StateViewModel : DemoPageBase,IAsyncDisposable
{
    private readonly NetworkMonitorService _networkService;

    private readonly CancellationTokenSource _cts = new ();

    [ObservableProperty] 
    private bool isOnline;
    
    [ObservableProperty]
    private string statusText = "正在检测网络...";

    public StateViewModel(NetworkMonitorService networkService) : base("状态指示",MaterialIconKind.PowerSocketUnitedStates)
    {
        _networkService = networkService;

        _ = StartMonitoringAsync();
    }

    private async Task StartMonitoringAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                bool online = await _networkService.CheckNetworkAsync();

                IsOnline = online;
                StatusText = online ? "网络已连接" : "网络不可用";

                await Task.Delay(TimeSpan.FromSeconds(5), _cts.Token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();

        _cts.Dispose();

        await Task.CompletedTask;
    }
}
public class NetworkMonitorService
{
    private static readonly HttpClient Client = new HttpClient(
        new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback =
                (message, certificate, chain, errors) => true
        })
    {
        Timeout = TimeSpan.FromSeconds(5)
    };
    private const string TestUrl = "https://www.msftconnecttest.com/connecttest.txt";

    public async Task<bool> CheckNetworkAsync()
    {
        try
        {
            using var response = await Client.GetAsync(TestUrl);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            return false;
        }
    }
}