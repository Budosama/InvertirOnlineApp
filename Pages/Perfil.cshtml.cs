using InvertirOnlineApp.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace InvertirOnlineApp.Pages
{
    /// <summary>Test de perfil de inversor. El resultado ajusta el diagnóstico y las sugerencias de Mi portafolio.</summary>
    public class PerfilModel : PageModel
    {
        public InvestorProfile? Perfil { get; private set; }
        public bool MostrarTest { get; private set; }
        public string? Error { get; private set; }
        public int[] Respuestas { get; private set; } = Array.Empty<int>();

        public void OnGet(bool editar = false)
        {
            ViewData["Title"] = "Mi perfil de inversor";
            Perfil = InvestorProfile.Read(Request);
            MostrarTest = editar || Perfil == null;
            Respuestas = Perfil?.Respuestas ?? Array.Empty<int>();
        }

        public IActionResult OnPost()
        {
            ViewData["Title"] = "Mi perfil de inversor";
            var n = InvestorProfile.Test.Length;
            var answers = new int[n];
            for (int i = 0; i < n; i++)
                answers[i] = int.TryParse(Request.Form[$"r{i}"], out var v) && v >= 0 && v < InvestorProfile.Test[i].Opciones.Length ? v : -1;
            if (answers.Any(a => a < 0))
            {
                Error = "Respondé todas las preguntas para calcular tu perfil.";
                MostrarTest = true;
                Respuestas = answers;
                return Page();
            }
            InvestorProfile.FromAnswers(answers).Save(Response);
            return RedirectToPage("/Perfil", new { listo = 1 });
        }

        public IActionResult OnPostBorrar()
        {
            InvestorProfile.Clear(Response);
            return RedirectToPage("/Perfil");
        }
    }
}
