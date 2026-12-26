using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services.Data
{
    /// <summary>Tenencias del portafolio de IOL traducidas a activos analizables.</summary>
    public static class PortfolioHoldings
    {
        public record Item(Asset Asset, Holding Holding);

        /// <summary>Devuelve las acciones y CEDEARs del portafolio (sin bonos, letras ni FCIs), por símbolo.</summary>
        public static async Task<Dictionary<string, Item>> LoadAsync(IolClient iol, string? accessToken, MarketQuotesService? quotes = null)
        {
            var result = new Dictionary<string, Item>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(accessToken)) return result;
            var p = await iol.GetPortfolioAsync(accessToken);
            if (p?.activos == null || p.activos.Count == 0) return result;
            // Tenencias en dólares a pesos, para que el peso de cada una en la cartera sea correcto
            if (quotes != null && p.activos.Any(InvertirOnlineApp.Services.PortfolioCurrency.EsDolar))
            {
                decimal? mep = null;
                try { mep = (await quotes.GetAsync()).Mep; } catch { }
                InvertirOnlineApp.Services.PortfolioCurrency.Normalize(p.activos, mep);
            }

            var total = p.activos.Sum(a => a.valorizado);
            foreach (var a in p.activos)
            {
                var asset = AssetCatalog.FromIol(a.titulo.simbolo, a.titulo.tipo);
                if (asset == null || result.ContainsKey(asset.Symbol)) continue;
                result[asset.Symbol] = new Item(asset, new Holding
                {
                    Cantidad = a.cantidad,
                    Ppc = a.ppc,
                    GananciaPct = a.gananciaPorcentaje,
                    Valorizado = a.valorizado,
                    PesoPct = total > 0 ? a.valorizado / total * 100 : 0,
                });
            }
            return result;
        }
    }
}
