using System.Text.Json;
using InvertirOnlineApp.Models;

public class BancoInfoService
{
    private readonly HttpClient _httpClient;

    public BancoInfoService(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    /// <summary>Tasas de plazo fijo por banco. Si la API externa falla devuelve una lista vacía (antes rompía Mi Portafolio).</summary>
    public async Task<List<BancoInfo>> GetBancoInfoAsync()
    {
        try
        {
            var response = await _httpClient.GetAsync("https://api.argentinadatos.com/v1/finanzas/tasas/plazoFijo");
            if (!response.IsSuccessStatusCode) return new List<BancoInfo>();
            var bancos = JsonSerializer.Deserialize<List<BancoInfo>>(await response.Content.ReadAsStringAsync());
            return bancos?.OrderByDescending(b => b.tnaClientes ?? 0).ToList() ?? new List<BancoInfo>();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"No se pudieron obtener las tasas de los bancos: {ex.Message}");
            return new List<BancoInfo>();
        }
    }
}
