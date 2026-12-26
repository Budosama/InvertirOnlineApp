using System.Text.Json;
using InvertirOnlineApp.Models;
using InvertirOnlineApp.Services.Data;

public class BancoInfoService
{
    private readonly HttpClient _httpClient;
    private readonly DataCache _cache;

    public BancoInfoService(HttpClient httpClient, DataCache cache)
    {
        _httpClient = httpClient;
        _cache = cache;
    }

    /// <summary>
    /// Tasas de plazo fijo por banco (se guardan 30 minutos; si la fuente falla se usa lo último que llegó).
    /// Si no hay nada devuelve una lista vacía (antes rompía Mi Portafolio).
    /// </summary>
    public async Task<List<BancoInfo>> GetBancoInfoAsync()
    {
        var r = await _cache.GetOrCreateAsync("tasas_plazo_fijo", TimeSpan.FromMinutes(30), async () =>
        {
            try
            {
                var response = await _httpClient.GetAsync("https://api.argentinadatos.com/v1/finanzas/tasas/plazoFijo");
                if (!response.IsSuccessStatusCode) return null;
                var bancos = JsonSerializer.Deserialize<List<BancoInfo>>(await response.Content.ReadAsStringAsync());
                return bancos is { Count: > 0 } ? bancos.OrderByDescending(b => b.tnaClientes ?? 0).ToList() : null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"No se pudieron obtener las tasas de los bancos: {ex.Message}");
                return null;
            }
        });
        return r.Value ?? new List<BancoInfo>();
    }
}
