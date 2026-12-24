using System.Text.Json;
using InvertirOnlineApp.Models;

public class EconomiaService
{
    private readonly HttpClient _httpClient;

    public EconomiaService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>Variables del BCRA. Si la API falla devuelve una lista vacía en lugar de romper la página.</summary>
    public async Task<List<VariableEconomica>> GetVariablesEconomicasAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("https://api.bcra.gob.ar/estadisticas/v4.0/Monetarias");
            if (!response.IsSuccessStatusCode) return new List<VariableEconomica>();
            var apiResponse = JsonSerializer.Deserialize<ApiResponse>(await response.Content.ReadAsStringAsync());
            return apiResponse?.results ?? new List<VariableEconomica>();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"No se pudieron obtener las variables del BCRA: {ex.Message}");
            return new List<VariableEconomica>();
        }
    }

    public async Task<decimal?> GetRiesgoPaisAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("https://api.argentinadatos.com/v1/finanzas/indices/riesgo-pais/ultimo");
            if (!response.IsSuccessStatusCode) return null;
            var apiResponse = JsonSerializer.Deserialize<RiesgoPais>(await response.Content.ReadAsStringAsync());
            return apiResponse?.valor;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"No se pudo obtener el riesgo país: {ex.Message}");
            return null;
        }
    }
}
