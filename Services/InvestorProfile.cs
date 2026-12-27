using System.Text;
using System.Text.Json;

namespace InvertirOnlineApp.Services
{
    /// <summary>
    /// Perfil de inversor: resultado del test (tolerancia al riesgo), horizonte y objetivo.
    /// Se guarda en una cookie del navegador (no hay datos personales: solo las respuestas resumidas).
    /// </summary>
    public class InvestorProfile
    {
        public int Puntaje { get; set; }
        /// <summary>Tolerancia según el test: Conservador, Moderado o Agresivo.</summary>
        public string Tolerancia { get; set; } = "Moderado";
        /// <summary>corto (menos de 1 año), mediano (1 a 3) o largo (más de 3).</summary>
        public string Horizonte { get; set; } = "largo";
        /// <summary>preservar, ingresos o crecimiento.</summary>
        public string Objetivo { get; set; } = "crecimiento";
        public DateTime Fecha { get; set; }
        /// <summary>Respuestas (índice elegido por pregunta), para volver a mostrar el test completo.</summary>
        public int[] Respuestas { get; set; } = Array.Empty<int>();

        /// <summary>
        /// Perfil de la cartera recomendada: la tolerancia, bajando un escalón si el horizonte es corto
        /// (con plata que se necesita pronto no conviene arriesgar aunque uno tolere las bajas).
        /// </summary>
        public string Efectivo => Horizonte == "corto"
            ? Tolerancia switch { "Agresivo" => "Moderado", _ => "Conservador" }
            : Tolerancia;

        public Targets Objetivos => TargetsFor(Efectivo);

        public string HorizonteTexto => Horizonte switch { "corto" => "corto plazo", "mediano" => "mediano plazo", _ => "largo plazo" };
        public string ObjetivoTexto => Objetivo switch { "preservar" => "cuidar el capital", "ingresos" => "ganarle a la inflación con poco riesgo", _ => "hacer crecer el capital" };

        // ---- Cartera modelo por perfil ----
        public record Targets(string Perfil, int RvMin, int RvMax, int RvObjetivo, int CriptoMax, int MaxPosicion, int DolarMin, string Descripcion);

        public static class Modelo
        {
            public static readonly Targets Conservador = new("Conservador", 10, 30, 20, 2, 10, 30,
                "La mayor parte en renta fija y liquidez (LECAPs, FCI money market y de renta fija, bonos cortos), con una porción chica en acciones o CEDEARs.");
            public static readonly Targets Moderado = new("Moderado", 40, 60, 50, 5, 15, 40,
                "Mitad renta variable (CEDEARs diversificados, algo de acciones argentinas) y mitad renta fija para amortiguar las bajas.");
            public static readonly Targets Agresivo = new("Agresivo", 70, 90, 80, 10, 20, 50,
                "Mayormente renta variable (CEDEARs y acciones) para crecer a largo plazo, con algo de renta fija como reserva y cripto como apuesta chica.");
        }

        public static Targets TargetsFor(string perfil) => perfil switch
        {
            "Conservador" => Modelo.Conservador,
            "Agresivo" => Modelo.Agresivo,
            _ => Modelo.Moderado,
        };

        // ---- Test ----
        public record Opcion(string Texto, int Puntos);
        public record Pregunta(string Id, string Texto, Opcion[] Opciones);

        public static readonly Pregunta[] Test =
        {
            new("horizonte", "¿Para cuándo vas a necesitar esta plata?", new Opcion[] { new("En menos de 1 año", 0), new("Entre 1 y 3 años", 2), new("Entre 3 y 5 años", 3), new("En más de 5 años", 4) }),
            new("objetivo", "¿Qué buscás principalmente con tus inversiones?", new Opcion[] { new("Cuidar lo que tengo, aunque gane poco", 0), new("Ganarle a la inflación con poco riesgo", 1), new("Hacer crecer mi capital aunque haya altibajos", 3), new("El mayor crecimiento posible, aunque haya bajas fuertes", 4) }),
            new("caida", "Si tu cartera cae 20 % en un mes, ¿qué hacés?", new Opcion[] { new("Vendo todo para no perder más", 0), new("Vendo una parte", 1), new("Espero a que se recupere", 3), new("Aprovecho para comprar más", 4) }),
            new("experiencia", "¿Qué experiencia tenés invirtiendo?", new Opcion[] { new("Ninguna o solo plazo fijo", 0), new("FCI o bonos", 1), new("Acciones o CEDEARs hace poco", 2), new("Acciones y CEDEARs desde hace años", 3), new("También opciones, cripto o trading activo", 4) }),
            new("emergencia", "¿Tenés un fondo de emergencia (3 a 6 meses de gastos) aparte de esta inversión?", new Opcion[] { new("No", 0), new("En parte", 1), new("Sí", 3) }),
            new("porcion", "¿Qué parte de tus ahorros es esta cartera?", new Opcion[] { new("Casi todo", 0), new("Más de la mitad", 1), new("Menos de la mitad", 3), new("Una parte chica", 4) }),
            new("ingresos", "¿Qué tan estables son tus ingresos?", new Opcion[] { new("Inestables", 0), new("Variables", 1), new("Estables", 3), new("Muy estables y en crecimiento", 4) }),
            new("frase", "¿Con qué frase te identificás más?", new Opcion[] { new("Prefiero ganar poco pero seguro", 0), new("Acepto alguna baja para ganar un poco más", 2), new("Acepto bajas fuertes si a la larga gano más", 4) }),
        };

        public static int MaxPuntaje => Test.Sum(p => p.Opciones.Max(o => o.Puntos));

        /// <summary>Arma el perfil a partir de las respuestas (índice de opción por pregunta).</summary>
        public static InvestorProfile FromAnswers(int[] answers)
        {
            var pts = 0;
            for (int i = 0; i < Test.Length; i++)
                if (i < answers.Length && answers[i] >= 0 && answers[i] < Test[i].Opciones.Length) pts += Test[i].Opciones[answers[i]].Puntos;
            var pct = pts * 100 / Math.Max(1, MaxPuntaje);
            var hor = answers.Length > 0 ? answers[0] switch { 0 => "corto", 1 => "mediano", _ => "largo" } : "largo";
            var obj = answers.Length > 1 ? answers[1] switch { 0 => "preservar", 1 => "ingresos", _ => "crecimiento" } : "crecimiento";
            var tol = pct < 38 ? "Conservador" : pct < 70 ? "Moderado" : "Agresivo";
            // Si el objetivo es cuidar el capital, no se recomienda más que moderado
            if (obj == "preservar" && tol == "Agresivo") tol = "Moderado";
            return new InvestorProfile { Puntaje = pts, Tolerancia = tol, Horizonte = hor, Objetivo = obj, Fecha = Clock.ArgentinaNow, Respuestas = answers };
        }

        // ---- Guardado en cookie ----
        public const string CookieName = "CapitalLoop.Perfil";

        public static InvestorProfile? Read(HttpRequest req)
        {
            if (!req.Cookies.TryGetValue(CookieName, out var raw) || string.IsNullOrEmpty(raw)) return null;
            try
            {
                var json = Encoding.UTF8.GetString(Convert.FromBase64String(raw));
                var p = JsonSerializer.Deserialize<InvestorProfile>(json);
                return p is { Respuestas.Length: > 0 } ? p : null;
            }
            catch { return null; }
        }

        public void Save(HttpResponse res)
        {
            var raw = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this)));
            res.Cookies.Append(CookieName, raw, new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1), HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, IsEssential = true,
            });
        }

        public static void Clear(HttpResponse res) => res.Cookies.Delete(CookieName);
    }
}
