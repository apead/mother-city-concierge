using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AGUIShowcase.Desktop.Model;

namespace AGUIShowcase.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly HttpClient _http;

    public MainViewModel(HttpClient http, string serverUrl, Action<Action> post)
    {
        _http = http;
        ServerUrl = serverUrl;
        Pages = [.. Scenarios.All.Select(s => new ScenarioViewModel(s, http, () => Server, post))];
        SelectedPage = Pages[0];
    }

    public IReadOnlyList<ScenarioViewModel> Pages { get; }

    [ObservableProperty]
    public partial ScenarioViewModel SelectedPage { get; set; }

    [ObservableProperty]
    public partial string ServerUrl { get; set; }

    [ObservableProperty]
    public partial string Connection { get; set; } = "Not checked";

    [ObservableProperty]
    public partial bool IsConnected { get; set; }

    /// <exception cref="InvalidOperationException">The server box does not hold an HTTP URL.</exception>
    private Uri Server =>
        Uri.TryCreate(ServerUrl.Trim().TrimEnd('/') + "/", UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "https+http"
            ? uri
            : throw new InvalidOperationException($"'{ServerUrl}' is not a valid http(s) server URL.");

    [RelayCommand]
    public async Task CheckConnection()
    {
        Connection = "Checking…";
        IsConnected = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var response = await _http.GetAsync(new Uri(Server, "health"), timeout.Token);
            response.EnsureSuccessStatusCode();
            IsConnected = true;
            Connection = "Connected";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            Connection = "Server unreachable";
        }
    }
}
