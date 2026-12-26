using InvertirOnlineApp.Models;

namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Junta las dos miradas: el fundamental dice QUÉ vale la pena tener y el técnico dice CUÁNDO.
    /// No es una recomendación de inversión: es una guía para ordenar la decisión.
    /// </summary>
    public static class DecisionEngine
    {
        public static Decision Combine(FundamentalReport? f, TechnicalReport? t, Holding? holding)
        {
            using var _ = CultureScope.EsAr();
            var d = new Decision();
            bool hasF = f != null && f.Error == null && f.Pillars.Count > 0 && f.Confidence >= 40;
            bool hasT = t != null && t.Error == null && t.Price.HasValue;
            int? fs = hasF ? f!.Score : null;
            int? ts = hasT ? t!.Score : null;
            bool up = hasT && t!.Sma200.HasValue && t.Price > t.Sma200;
            bool stretched = hasT && t!.Overextended;
            bool cheap = hasF && !f!.FairValueUncertain && f.Upside >= 10;
            bool expensive = hasF && !f!.FairValueUncertain && f.Upside <= -20;

            if (!hasT && !hasF)
            {
                d.Action = "Sin datos"; d.Headline = "No hay datos suficientes para opinar.";
                return d;
            }

            if (!hasF)
            {
                // ETF, cripto o sin datos fundamentales: solo técnico
                d.Action = t!.Signal; d.Tone = t.SignalTone;
                d.Headline = "Solo análisis técnico (sin datos fundamentales para este activo).";
            }
            else if (!hasT)
            {
                d.Action = fs >= 65 ? "Buena candidata" : fs >= 45 ? "Neutral" : "Evitar";
                d.Tone = fs >= 65 ? "good" : fs >= 45 ? "neutral" : "bad";
                d.Headline = "Solo análisis fundamental (sin precios recientes para medir el momento).";
            }
            else if (fs >= 65 && ts >= 60)
            {
                d.Action = stretched ? "Comprar escalonado" : "Comprar";
                d.Tone = "good";
                d.Headline = stretched
                    ? "Buena empresa con tendencia a favor, pero el precio está estirado: comprá en partes o esperá un retroceso."
                    : "Buena empresa y el precio acompaña: es el escenario más favorable.";
            }
            else if (fs >= 65 && ts < 45)
            {
                d.Action = "Acumular de a poco";
                d.Tone = "warn";
                d.Headline = "Buena empresa en baja: si te interesa, comprá en tramos chicos y sin apuro hasta que la tendencia gire.";
            }
            else if (fs >= 65)
            {
                d.Action = "Acumular"; d.Tone = "good";
                d.Headline = "Buena empresa en un momento técnico neutro.";
            }
            else if (fs >= 45)
            {
                (d.Action, d.Tone, d.Headline) = ts >= 60
                    ? ("Mantener", "neutral", "Empresa del montón con buen momento: si entrás, que sea con stop.")
                    : ts < 45
                        ? ("Esperar", "warn", "Empresa del montón y en baja: no hay apuro por entrar.")
                        : ("Mantener", "neutral", "Sin ventaja clara ni en el negocio ni en el precio.");
            }
            else
            {
                (d.Action, d.Tone, d.Headline) = ts >= 60
                    ? ("Solo especulación", "warn", "Fundamentos débiles aunque el precio suba: si operás, que sea corto plazo y con stop.")
                    : ("Evitar", "bad", "Fundamentos débiles y precio en baja.");
            }

            if (hasF)
            {
                d.Reasons.Add($"Fundamental {fs}/100 ({f!.Verdict}).");
                if (f.FairValueUncertain)
                    d.Reasons.Add("Valor razonable incierto: los métodos de valuación no coinciden.");
                else if (f.Upside.HasValue)
                    d.Reasons.Add($"Valor razonable estimado {f.FairValue:0.##} {f.Currency} ({(f.Upside >= 0 ? "+" : "")}{f.Upside:0}% vs. precio): {f.ValuationLabel.ToLowerInvariant()}.");
            }
            if (hasT)
            {
                d.Reasons.Add($"Técnico {ts}/100: {t!.Setup.ToLowerInvariant()}.");
                if (t.StopLoss.HasValue)
                    d.Reasons.Add($"Stop sugerido {t.StopLoss:0.##} ({t.RiskToStopPct:0.#}% de riesgo desde el precio actual).");
            }
            if (cheap && hasT && !up) d.Reasons.Add("Está barata, pero las acciones baratas pueden seguir bajando: la tendencia todavía no acompaña.");
            if (expensive) d.Reasons.Add("El precio ya descuenta mucho optimismo: el margen de error es chico.");

            if (holding != null)
            {
                string peso = holding.PesoPct > 0 ? $" Pesa {holding.PesoPct:0.#}% de tu cartera." : "";
                d.IfHolding = d.Action switch
                {
                    "Evitar" => $"La tenés ({holding.GananciaPct:+0.#;-0.#}%).{peso} Considerá reducirla o salir si pierde el stop.",
                    "Solo especulación" => $"La tenés ({holding.GananciaPct:+0.#;-0.#}%).{peso} Protegé la ganancia con un stop; no le sumes como inversión de largo plazo.",
                    "Acumular de a poco" => $"La tenés ({holding.GananciaPct:+0.#;-0.#}%).{peso} No vendas solo por la caída si la empresa sigue sana.",
                    "Comprar escalonado" when holding.PesoPct > 15 => $"La tenés ({holding.GananciaPct:+0.#;-0.#}%).{peso} Ya es una posición grande: no hace falta sumar más.",
                    _ => $"La tenés ({holding.GananciaPct:+0.#;-0.#}%).{peso}",
                };
            }
            return d;
        }
    }
}
