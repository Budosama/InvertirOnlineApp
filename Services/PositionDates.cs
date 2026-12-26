using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// Fecha en que empezó la posición que tenés hoy de cada especie, recorriendo compras y ventas en orden.
    /// Si vendiste todo y volviste a comprar, cuenta desde la recompra. Las ventas parciales no cambian la fecha.
    /// </summary>
    public static class PositionDates
    {
        public static Dictionary<string, DateTime> Compute(IEnumerable<Operacion> operaciones)
        {
            var result = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in operaciones.Where(o => o.simbolo != null && o.fechaOperada != null && (o.cantidadOperada ?? 0) > 0)
                                         .GroupBy(o => o.simbolo!, StringComparer.OrdinalIgnoreCase))
            {
                decimal qty = 0;
                DateTime? start = null;
                foreach (var o in g.OrderBy(o => o.fechaOperada))
                {
                    var tipo = (o.tipo ?? "").ToLowerInvariant();
                    var q = o.cantidadOperada!.Value;
                    if (tipo.StartsWith("compra") || tipo.Contains("suscrip"))
                    {
                        if (qty <= 0.0001m) { start = o.fechaOperada; qty = 0; }
                        qty += q;
                    }
                    else if (tipo.StartsWith("venta") || tipo.Contains("rescate"))
                    {
                        qty -= q;
                        // Se quedó en cero (o en negativo: la compra fue antes del período consultado)
                        if (qty <= 0.0001m) { start = null; qty = 0; }
                    }
                }
                if (start != null && qty > 0) result[g.Key] = start.Value;
            }
            return result;
        }
    }
}
