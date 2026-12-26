using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Página para respuestas sin contenido: 404 (no existe), 429 (demasiados intentos) y otras.</summary>
    [IgnoreAntiforgeryToken]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public class EstadoModel : PageModel
    {
        public int Code { get; private set; } = 404;
        public string Title => Code switch
        {
            404 => "Esta página no existe",
            429 => "Demasiados intentos seguidos",
            401 or 403 => "Tenés que ingresar de nuevo",
            _ => "Algo no salió bien",
        };
        public string Message => Code switch
        {
            404 => "Puede que el enlace esté mal escrito o que la página se haya movido.",
            429 => "Por seguridad frenamos los ingresos por un minuto. Esperá un momento y volvé a probar.",
            401 or 403 => "Tu sesión venció o no tiene permiso para ver esto.",
            _ => $"El servidor respondió con el código {Code}. Probá de nuevo en unos minutos.",
        };
        public bool LoggedIn { get; private set; }

        public void OnGet(int? code)
        {
            Code = code is >= 400 and < 600 ? code.Value : 404;
            LoggedIn = !string.IsNullOrEmpty(HttpContext.Session.GetString(InvertirOnlineApp.Services.Data.IolClient.SessionToken));
            Response.StatusCode = Code;
            ViewData["Title"] = Title;
        }
    }
}
