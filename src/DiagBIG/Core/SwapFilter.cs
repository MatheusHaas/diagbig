using System;
using System.Collections.Generic;
using System.Linq;

namespace DiagBIG.Core
{
    /// <summary>
    /// Filtro ÚNICO do veredito "TROCAR O SERVIDOR/DISCO e reinstalar" (caso 3 do N1), igual ao modo de exibição personalizado
    /// do Visualizador de Eventos: log Sistema, fontes disk, Disk, Ntfs (Microsoft-Windows-Ntfs), Ntfs (Ntfs), NtfsLog_&lt;hash&gt; e
    /// Ntfs-UBPM, níveis CRÍTICO e ERRO, com no máximo 60 dias (Config.SwapMaxAgeDays), qualquer que seja o período escolhido
    /// (período de 7/30 dias: o histórico antes do período também entra se tiver até 60 dias; período de 90: o que passa de 60 não entra). Nada mais decide a troca: SMART, DISM/SFC, banco recém-instalado,
    /// avisos (disk 153/51, reset 129), eventos com mais de 60 dias, RAM e outras fontes (volmgr, storahci, controladoras RAID) só informam.
    /// O sufixo do NtfsLog_ muda de um Windows para outro, por isso vale qualquer NtfsLog_*.
    /// </summary>
    public static class SwapFilter
    {
        /// <summary>Nomes de provedor (sem diferenciar maiúsculas): "disk"/"Disk", "Ntfs", "Microsoft-Windows-Ntfs", "Microsoft-Windows-Ntfs-UBPM".</summary>
        static readonly string[] ExactSources = { "disk", "Ntfs", "Microsoft-Windows-Ntfs", "Microsoft-Windows-Ntfs-UBPM", "Ntfs-UBPM" };
        static readonly string[] PrefixSources = { "Microsoft-Windows-NtfsLog_", "NtfsLog_" };

        public const string LevelCritical = "Crítico";
        public const string LevelError = "Erro";

        /// <summary>"nos últimos 60 dias".</summary>
        public static readonly string Window = "nos últimos " + Config.SwapMaxAgeDays + " dias";

        /// <summary>Texto curto do filtro, para o relatório.</summary>
        public static readonly string Description = "Crítico/Erro do log Sistema das fontes disk, Ntfs, Microsoft-Windows-Ntfs, NtfsLog_* e Ntfs-UBPM, " + Window;

        public static bool IsSource(string provider)
        {
            if (string.IsNullOrEmpty(provider)) return false;
            foreach (string s in ExactSources) if (string.Equals(provider, s, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (string s in PrefixSources) if (provider.StartsWith(s, StringComparison.OrdinalIgnoreCase) && provider.Length > s.Length) return true;
            return false;
        }

        public static bool IsLevel(string level)
        {
            return string.Equals(level, LevelCritical, StringComparison.OrdinalIgnoreCase) || string.Equals(level, LevelError, StringComparison.OrdinalIgnoreCase);
        }

        public static bool Matches(Occurrence o)
        {
            return o != null && IsLevel(o.Level) && IsSource(o.Source);
        }

        public static DateTime Limit(ReportData d)
        {
            DateTime now = d != null && d.CollectedAt > new DateTime(2000, 1, 1) ? d.CollectedAt : DateTime.Now;
            return now.AddDays(-Config.SwapMaxAgeDays);
        }

        /// <summary>
        /// Eventos que passam no filtro e têm no máximo 60 dias: do bloco DISCO (período) e do histórico antes do período.
        /// Evento sem data não conta.
        /// </summary>
        public static List<Occurrence> Events(ReportData d)
        {
            if (d == null) return new List<Occurrence>();
            DateTime limit = Limit(d);
            return d.Sections.SelectMany(s => s.Blocks).Where(b => (b.Tag == BlockTag.Disk || b.Tag == BlockTag.DiskOld) && b.Verified)
                    .SelectMany(b => b.Occurrences).Where(o => Matches(o) && o.Time.HasValue && o.Time.Value >= limit).ToList();
        }

        public static bool Applies(ReportData d)
        {
            return Events(d).Count > 0;
        }

        /// <summary>"disk 7 (3x), Ntfs 55 (1x); último em 12/09/2026 10:15".</summary>
        public static string Describe(IList<Occurrence> events)
        {
            if (events == null || events.Count == 0) return "";
            var parts = events.GroupBy(o => Grouping.ShortSource(o.Source) + " " + o.EventId, StringComparer.OrdinalIgnoreCase)
                              .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                              .Select(g => g.Key + " (" + g.Count() + "x)").ToList();
            var last = events.Where(o => o.Time.HasValue).Select(o => o.Time.Value).DefaultIfEmpty().Max();
            return string.Join(", ", parts.ToArray()) +
                   (last > DateTime.MinValue ? "; último em " + last.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "");
        }
    }
}
