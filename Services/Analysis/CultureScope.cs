using System.Globalization;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Formatea los textos de los análisis en castellano rioplatense (coma decimal) sin cambiar
    /// la cultura del resto de la aplicación. Se usa con "using var _ = CultureScope.EsAr();".
    /// </summary>
    public sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _prev;
        private CultureScope(CultureInfo c) { _prev = CultureInfo.CurrentCulture; CultureInfo.CurrentCulture = c; }
        public static CultureScope EsAr() => new(CultureInfo.GetCultureInfo("es-AR"));
        public void Dispose() => CultureInfo.CurrentCulture = _prev;
    }
}
