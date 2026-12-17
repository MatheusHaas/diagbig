using System;
using System.Collections.Generic;
using System.Linq;

namespace DiagBIG.Core
{
    /// <summary>
    /// O que DECIDE os casos do banco (só tabelas, reinstalar, terminal saudável, causas e ONDE ESTÁ O PROBLEMA) é só o que
    /// aconteceu NO DIA da execução do DiagBIG: linhas do .err ativo (o que o banco está gravando; os outros .err não são lidos)
    /// e eventos do banco no Windows com data de hoje. Linha sem data não decide nada. O bloco do banco no relatório continua
    /// listando o período inteiro, para consulta.
    /// </summary>
    public static class DbToday
    {
        public static DateTime Day(ReportData d)
        {
            DateTime now = d != null && d.CollectedAt > new DateTime(2000, 1, 1) ? d.CollectedAt : DateTime.Now;
            return now.Date;
        }

        public static bool IsDbTag(string tag)
        {
            return tag == BlockTag.Db || tag == BlockTag.DbEvents;
        }

        public static bool IsToday(ReportData d, Occurrence o)
        {
            return o != null && o.Time.HasValue && o.Time.Value.Date == Day(d);
        }

        /// <summary>Filtra só quando a tag é do banco; as outras passam inteiras.</summary>
        public static IEnumerable<Occurrence> Filter(ReportData d, string tag, IEnumerable<Occurrence> occ)
        {
            return IsDbTag(tag) ? occ.Where(o => IsToday(d, o)) : occ;
        }

        /// <summary>Quantas ocorrências do banco do período ficaram fora da decisão por não serem de hoje.</summary>
        public static int Ignored(ReportData d)
        {
            if (d == null) return 0;
            return d.Sections.SelectMany(s => s.Blocks).Where(b => IsDbTag(b.Tag) && b.Verified).SelectMany(b => b.Occurrences).Count(o => !IsToday(d, o));
        }

        public static string Note(ReportData d)
        {
            int n = Ignored(d);
            if (n == 0) return null;
            return "BANCO: só as linhas do .err ativo e os eventos do banco de HOJE (" + Day(d).ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture) +
                   ") decidem o caso; " + n + " ocorrência(s) de dias anteriores ficam só no relatório completo, para consulta.";
        }
    }
}
