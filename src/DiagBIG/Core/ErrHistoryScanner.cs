using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace DiagBIG.Core
{
    /// <summary>Uma tabela citada com erro no trecho antigo do .err (antes da janela lida em detalhe).</summary>
    public class TableHistory
    {
        public string Table { get; set; }
        public int Lines { get; set; }
        public int Corrupted { get; set; }
        public int RecordNotFound { get; set; }
        public int IndexTree { get; set; }
        public int FutureTrxId { get; set; }
        public DateTime? First { get; set; }
        public DateTime? Last { get; set; }
        public string Sample { get; set; }
        public bool Suspicious { get { return Lines > 0; } }
    }

    public class CrashHistory
    {
        public string Code { get; set; }
        public int Count { get; set; }
        public List<DateTime> Dates { get; } = new List<DateTime>();
    }

    public class ErrHistory
    {
        public List<TableHistory> Tables { get; } = new List<TableHistory>();
        public List<CrashHistory> Crashes { get; } = new List<CrashHistory>();
        public long BytesScanned { get; set; }
        public long BytesTotal { get; set; }
        public bool Complete { get; set; }
        public TimeSpan Elapsed { get; set; }
        /// <summary>Data mais antiga alcançada pela varredura (se não completou, o que ficou para trás não foi visto).</summary>
        public DateTime? ReachedDate { get; set; }
    }

    /// <summary>
    /// Varre o trecho do .err que a leitura detalhada (últimos MB) não alcança. Lê em blocos, do fim para o começo
    /// (o mais recente primeiro), filtra por bytes e só decodifica as linhas que citam corrupção, queda ou transaction id inválido.
    /// Para por tempo se o disco for lento.
    /// </summary>
    public static class ErrHistoryScanner
    {
        static readonly byte[][] Markers =
        {
            Encoding.ASCII.GetBytes("orrupt"),
            Encoding.ASCII.GetBytes("Clustered record for sec rec"),
            Encoding.ASCII.GetBytes("newer than the system-wide"),
            Encoding.ASCII.GetBytes("got exception"),
            Encoding.ASCII.GetBytes("marked as crashed"),
        };
        static readonly Regex TableRx = new Regex(@"table\s+`([^`]+)`\.`([^`]+)`", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex ExceptionRx = new Regex(@"got exception (0x[0-9a-fA-F]+)", RegexOptions.Compiled);

        public static ErrHistory Scan(string path, long endOffset, TimeSpan budget)
        {
            return Scan(path, endOffset, budget, 4 * 1024 * 1024);
        }

        public static ErrHistory Scan(string path, long endOffset, TimeSpan budget, int chunkSize)
        {
            var sw = Stopwatch.StartNew();
            var res = new ErrHistory { BytesTotal = endOffset, Complete = true };
            var tables = new Dictionary<string, TableHistory>(StringComparer.OrdinalIgnoreCase);
            var crashes = new Dictionary<string, CrashHistory>(StringComparer.OrdinalIgnoreCase);
            Encoding latin1 = Encoding.GetEncoding("iso-8859-1");
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                long end = Math.Min(endOffset, fs.Length);
                res.BytesTotal = end;
                int mult = 1;
                byte[] buf = new byte[chunkSize];
                while (end > 0)
                {
                    if (sw.Elapsed > budget) { res.Complete = false; break; }
                    long want = Math.Min((long)chunkSize * mult, end);
                    long start = end - want;
                    if (buf.Length < want) buf = new byte[want];
                    fs.Seek(start, SeekOrigin.Begin);
                    int got = 0;
                    while (got < want)
                    {
                        int n = fs.Read(buf, got, (int)want - got);
                        if (n <= 0) break;
                        got += n;
                    }
                    int firstLine = 0;
                    if (start > 0)
                    {
                        int nl = Array.IndexOf(buf, (byte)'\n', 0, got);
                        if (nl < 0)
                        {
                            // Linha maior que o bloco (despejo binário sem quebra): aumenta o bloco; desiste acima de 64 MB.
                            if (want >= 64L * 1024 * 1024) { end = start; res.BytesScanned += want; mult = 1; continue; }
                            mult *= 2;
                            continue;
                        }
                        firstLine = nl + 1;
                        if (firstLine >= got)
                        {
                            // O bloco só tem o resto de uma linha e o seu "\n": sem linha inteira, não avançaria. Aumenta o bloco.
                            mult *= 2;
                            continue;
                        }
                    }
                    ScanBuffer(buf, firstLine, got, latin1, tables, crashes, res);
                    res.BytesScanned += got - firstLine;
                    end = start + firstLine;
                    mult = 1;
                    if (start == 0) break;
                }
            }
            sw.Stop();
            res.Elapsed = sw.Elapsed;
            res.Tables.AddRange(tables.Values.OrderByDescending(t => t.Lines));
            res.Crashes.AddRange(crashes.Values.OrderBy(c => c.Dates.Count > 0 ? c.Dates.Min() : DateTime.MaxValue));
            return res;
        }

        static void ScanBuffer(byte[] buf, int from, int to, Encoding enc, Dictionary<string, TableHistory> tables, Dictionary<string, CrashHistory> crashes, ErrHistory res)
        {
            int i = from;
            while (i < to)
            {
                int nl = Array.IndexOf(buf, (byte)'\n', i, to - i);
                int e = nl < 0 ? to : nl;
                if (e > i && LineHasMarker(buf, i, e))
                {
                    string line = enc.GetString(buf, i, Math.Min(e - i, 600)).TrimEnd('\r');
                    HandleLine(line, tables, crashes, res);
                }
                i = e + 1;
            }
        }

        static bool LineHasMarker(byte[] b, int s, int e)
        {
            for (int m = 0; m < Markers.Length; m++)
            {
                byte[] p = Markers[m];
                byte p0 = p[0];
                int last = e - p.Length;
                for (int k = s; k <= last; k++)
                {
                    if (b[k] != p0) continue;
                    int j = 1;
                    while (j < p.Length && b[k + j] == p[j]) j++;
                    if (j == p.Length) return true;
                }
            }
            return false;
        }

        static void HandleLine(string line, Dictionary<string, TableHistory> tables, Dictionary<string, CrashHistory> crashes, ErrHistory res)
        {
            DateTime? when = ErrLogAnalyzer.TryParseLineDate(line);
            if (when.HasValue && (res.ReachedDate == null || when.Value < res.ReachedDate.Value)) res.ReachedDate = when;
            Match ex = ExceptionRx.Match(line);
            if (ex.Success)
            {
                CrashHistory c;
                if (!crashes.TryGetValue(ex.Groups[1].Value, out c)) crashes[ex.Groups[1].Value] = c = new CrashHistory { Code = ex.Groups[1].Value.ToLowerInvariant() };
                c.Count++;
                if (when.HasValue && c.Dates.Count < 50) c.Dates.Add(when.Value);
                return;
            }
            Match m = TableRx.Match(line);
            if (!m.Success) return;
            // Dump de lock ("RECORD LOCKS ... of table") e afins não são corrupção.
            bool future = line.IndexOf("newer than the system-wide", StringComparison.Ordinal) >= 0;
            bool tree = line.IndexOf("Corruption of an index tree", StringComparison.Ordinal) >= 0;
            bool notFound = line.IndexOf("Clustered record for sec rec", StringComparison.Ordinal) >= 0;
            bool corrupt = line.IndexOf("orrupt", StringComparison.Ordinal) >= 0 || line.IndexOf("marked as crashed", StringComparison.Ordinal) >= 0;
            if (!(future || tree || notFound || corrupt)) return;
            string key = m.Groups[1].Value + "." + m.Groups[2].Value;
            TableHistory t;
            if (!tables.TryGetValue(key, out t)) tables[key] = t = new TableHistory { Table = key, Sample = line };
            t.Lines++;
            if (future) t.FutureTrxId++;
            else if (tree) t.IndexTree++;
            else if (notFound) t.RecordNotFound++;
            else t.Corrupted++;
            if (when.HasValue)
            {
                if (t.First == null || when.Value < t.First.Value) t.First = when;
                if (t.Last == null || when.Value > t.Last.Value) { t.Last = when; t.Sample = line; }
            }
        }


        /// <summary>Linhas do relatório com o que a varredura achou antes da janela lida em detalhe.</summary>
        public static List<string> Describe(ErrHistory h, DateTime since)
        {
            var l = new List<string>();
            string fmt = "dd/MM/yyyy";
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            l.Add("Varredura do resto do .err (antes dos últimos MB): " + ReportBuilder.FormatBytes(h.BytesScanned) + " em " + Math.Max(1, (int)h.Elapsed.TotalSeconds) + " s" +
                  (h.Complete ? ", arquivo inteiro" : ", INTERROMPIDA por tempo: só alcançou " + (h.ReachedDate.HasValue ? "desde " + h.ReachedDate.Value.ToString(fmt, ci) : "o trecho mais recente")));
            if (h.Tables.Count == 0) l.Add("  Nenhuma tabela citada com corrupção nesse trecho.");
            else
            {
                l.Add("  Tabelas citadas com erro nesse trecho (" + h.Tables.Count + "):");
                foreach (TableHistory t in h.Tables.Take(20))
                    l.Add("   - " + t.Table + ": " + Kinds(t) + (t.First.HasValue ? ", de " + t.First.Value.ToString(fmt, ci) + " até " + t.Last.Value.ToString(fmt, ci) : "") +
                          (t.Last.HasValue && t.Last.Value < since ? " (antes do período analisado)" : ""));
                if (h.Tables.Count > 20) l.Add("   ... e mais " + (h.Tables.Count - 20));
                l.Add("  Conferir CHECK TABLE em todas as tabelas acima: erro de índice só aparece no .err quando alguém usa o registro.");
            }
            foreach (CrashHistory c in h.Crashes)
            {
                var days = c.Dates.GroupBy(x => x.Date).OrderBy(g => g.Key).ToList();
                string when = days.Count == 0 ? "" : ", em " + string.Join(", ", days.Take(12).Select(g => g.Key.ToString("dd/MM", ci) + (c.Dates.Count == c.Count && g.Count() > 1 ? " (" + g.Count() + "x)" : "")).ToArray()) + (days.Count > 12 ? "..." : "");
                l.Add("  Queda do mysqld (got exception " + c.Code + "): " + c.Count + "x" + when);
            }
            return l;
        }

        /// <summary>Uma ocorrência por tabela cujo último erro caiu dentro do período, para o diagnóstico enxergar a tabela.</summary>
        public static List<Occurrence> ToOccurrences(ErrHistory h, DateTime since)
        {
            var r = new List<Occurrence>();
            foreach (TableHistory t in h.Tables)
            {
                if (!t.Last.HasValue || t.Last.Value < since) continue;
                r.Add(new Occurrence { Time = t.Last, Source = ".err", Level = "ERROR", Message = t.Sample, GroupKey = "[varredura anterior] " + ErrLogAnalyzer.Normalize(t.Sample), SummaryKey = "corrupt" });
            }
            return r;
        }

        /// <summary>Descrição curta do tipo de erro de uma tabela.</summary>
        public static string Kinds(TableHistory t)
        {
            var k = new List<string>();
            if (t.IndexTree > 0) k.Add("árvore do índice quebrada " + t.IndexTree + "x");
            if (t.RecordNotFound > 0) k.Add("registro do índice sem linha na tabela " + t.RecordNotFound + "x");
            if (t.Corrupted > 0) k.Add("corrupção " + t.Corrupted + "x");
            if (t.FutureTrxId > 0) k.Add("transaction id maior que o do sistema " + t.FutureTrxId + "x");
            return string.Join("; ", k.ToArray());
        }
    }
}
