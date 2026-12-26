using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Data;

public class EconomiaService
{
    private readonly HttpClient _httpClient;
    private readonly DataCache _cache;

    public EconomiaService(HttpClient httpClient, DataCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    /// <summary>Variables del BCRA (se guardan 1 hora). Si la API falla devuelve lo último que llegó o una lista vacía.</summary>
    public async Task<List<VariableEconomica>> GetVariablesEconomicasAsync()
    {
        var r = await _cache.GetOrCreateAsync("bcra_variables", TimeSpan.FromHours(1), async () =>
        {
            try
            {
                var response = await _httpClient.GetAsync("https://api.bcra.gob.ar/estadisticas/v4.0/Monetarias");
                if (!response.IsSuccessStatusCode) return null;
                var apiResponse = JsonSerializer.Deserialize<ApiResponse>(await response.Content.ReadAsStringAsync());
                return apiResponse?.results is { Count: > 0 } list ? list : null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"No se pudieron obtener las variables del BCRA: {ex.Message}");
                return null;
            }
        });
        return r.Value ?? new List<VariableEconomica>();
    }

    /// <summary>Riesgo país (se guarda 15 minutos).</summary>
    public async Task<decimal?> GetRiesgoPaisAsync()
    {
        var r = await _cache.GetOrCreateAsync("riesgo_pais", TimeSpan.FromMinutes(15), async () =>
        {
            try
            {
                var response = await _httpClient.GetAsync("https://api.argentinadatos.com/v1/finanzas/indices/riesgo-pais/ultimo");
                if (!response.IsSuccessStatusCode) return null;
                var apiResponse = JsonSerializer.Deserialize<RiesgoPais>(await response.Content.ReadAsStringAsync());
                return apiResponse?.valor is decimal v ? new[] { v } : null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"No se pudo obtener el riesgo país: {ex.Message}");
                return null;
            }
        });
        return r.Value?.Length > 0 ? r.Value[0] : null;
    }
}
