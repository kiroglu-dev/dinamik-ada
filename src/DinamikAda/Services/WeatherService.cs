using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using DinamikAda.Core;

namespace DinamikAda.Services;

/// <summary>Hava durumunu Open-Meteo'dan okur. Yalnızca hava widget'ı açıkken ve kullanıcı şehir yazmışsa çalışır; konum okunmaz.</summary>
public sealed class WeatherService : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1024 * 1024 };
    private string _query = "";
    private (string Query, string Name, double Latitude, double Longitude)? _place;
    private DateTime _next;
    private bool _busy;

    public WeatherReport? Report { get; private set; }
    public string City { get; private set; } = "";
    public string? Error { get; private set; }
    public bool HasCity => _query.Length > 0;

    public event Action? Changed;

    public void Poll(string city)
    {
        city = city.Trim();
        if (city != _query)
        {
            (_query, City, Report, Error, _next) = (city, city, null, null, default);
            Changed?.Invoke();
        }

        if (_query.Length == 0 || _busy || DateTime.UtcNow < _next) return;
        _busy = true;
        _next = DateTime.UtcNow.AddMinutes(20);
        Safe.Forget("Hava durumu", FetchAsync);
    }

    internal void Inject(string city, WeatherReport report) => (_query, City, Report, _next) = (city, city, report, DateTime.MaxValue);

    public void Dispose() => _http.Dispose();

    private async Task FetchAsync()
    {
        var query = _query;
        WeatherReport? report = null;
        string? error = null;
        var place = _place?.Query == query ? _place : null;
        try
        {
            place ??= await FindAsync(query);
            if (place is not { } at) error = Loc.T("Şehir bulunamadı", "City not found");
            else
            {
                string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
                report = WeatherReport.Parse(await _http.GetStringAsync(
                    $"https://api.open-meteo.com/v1/forecast?latitude={Number(at.Latitude)}&longitude={Number(at.Longitude)}&current=temperature_2m,weather_code,is_day&hourly=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=2"));
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException)
        {
            Log.Info("Hava durumu okunamadı: " + e.GetType().Name);
            error = Loc.T("Hava durumu okunamadı", "Couldn't load the weather");
        }

        Ui.Post(() =>
        {
            _busy = false;
            if (query != _query)
            {
                _next = default; // Bu arada şehir değişti, bir sonraki vuruşta yenisi okunur.
                return;
            }

            if (place is { } found) (_place, City) = (found, found.Name);
            // Bağlantı koptuğunda son bilinen hava ekranda kalsın.
            Report = report ?? Report;
            Error = error;
            if (error is not null) _next = DateTime.UtcNow.AddMinutes(3);
            Changed?.Invoke();
        });
    }

    private async Task<(string, string, double, double)?> FindAsync(string query)
    {
        using var document = JsonDocument.Parse(await _http.GetStringAsync(
            $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(query)}&count=1&language={(Loc.IsTurkish ? "tr" : "en")}&format=json"));
        if (!document.RootElement.TryGetProperty("results", out var results) || results.GetArrayLength() == 0) return null;
        var first = results[0];
        return (query, first.GetProperty("name").GetString() ?? query, first.GetProperty("latitude").GetDouble(), first.GetProperty("longitude").GetDouble());
    }
}
