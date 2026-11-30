using System;
using System.IO;
using System.Linq;
using System.Text;
using DiagBIG.Core;
using Xunit;

namespace DiagBIG.Tests
{
    public class ErrHistoryTests
    {
        static string Tmp(string content)
        {
            string p = Path.Combine(Path.GetTempPath(), "diagbig_hist_" + Guid.NewGuid().ToString("N") + ".err");
            File.WriteAllText(p, content, new UTF8Encoding(false));
            return p;
        }

        [Fact]
        public void AchaTabelasEQuedas_EmBlocosPequenos_ComEmendaDeLinha()
        {
            var sb = new StringBuilder();
            sb.Append("2026-10-18 12:00:54 7 [ERROR] InnoDB: Clustered record for sec rec not found index `tipo_rotina` of table `gerente`.`plugpharma_atividades`\n");
            for (int i = 0; i < 300; i++) sb.Append("2026-10-19 10:00:00 0 [Note] InnoDB: linha de enchimento numero " + i + "\n");
            sb.Append("2026-11-10  0:38:00 9 [Warning] InnoDB: A transaction id in a record of table `gerente`.`estoque_comunic` is newer than the system-wide maximum.\n");
            sb.Append("260915 14:45:23 [ERROR] mysqld got exception 0xc0000005 ;\n");
            sb.Append("2026-11-11 10:00:00 9 [Note] RECORD LOCKS space id 5 index PRIMARY of table `gerente`.`produto` trx id 7 lock_mode X\n"); // lock, não é corrupção
            sb.Append("2026-11-12 10:00:00 9 [ERROR] InnoDB: Index `date_time` of table `gerente`.`edelivery_track` is corrupted\n");
            sb.Append("2026-11-13 10:00:00 9 [ERROR] InnoDB: Corruption of an index tree: table `gerente`.`trigger_comunc_log_exec` index `PRIMARY`, father ptr page no 1\n");
            string p = Tmp(sb.ToString());
            try
            {
                long size = new FileInfo(p).Length;
                foreach (int chunk in new[] { 64, 257, 4096, 4 * 1024 * 1024 })
                {
                    ErrHistory h = ErrHistoryScanner.Scan(p, size, TimeSpan.FromSeconds(30), chunk);
                    Assert.True(h.Complete);
                    var names = h.Tables.Select(t => t.Table).OrderBy(x => x).ToList();
                    Assert.Equal(new[] { "gerente.edelivery_track", "gerente.estoque_comunic", "gerente.plugpharma_atividades", "gerente.trigger_comunc_log_exec" }, names);
                    Assert.DoesNotContain("gerente.produto", names);
                    Assert.Equal(1, h.Crashes.Single().Count);
                    Assert.Equal("0xc0000005", h.Crashes.Single().Code);
                }
            }
            finally { File.Delete(p); }
        }

        [Fact]
        public void ToOccurrences_SoTabelasDentroDoPeriodo_EDiagnosticoEnxerga()
        {
            string p = Tmp("2026-10-18 12:00:54 7 [ERROR] InnoDB: Clustered record for sec rec not found index `tipo_rotina` of table `gerente`.`plugpharma_atividades`\n" +
                           "2026-11-10  0:38:00 9 [Warning] InnoDB: A transaction id in a record of table `gerente`.`estoque_comunic` is newer than the system-wide maximum.\n");
            try
            {
                ErrHistory h = ErrHistoryScanner.Scan(p, new FileInfo(p).Length, TimeSpan.FromSeconds(30));
                var occ = ErrHistoryScanner.ToOccurrences(h, new DateTime(2026, 10, 26));
                Assert.Single(occ);
                Assert.Contains("gerente.estoque_comunic", Diagnosis.DamagedTables(occ));
                string txt = string.Join("\n", ErrHistoryScanner.Describe(h, new DateTime(2026, 10, 26)).ToArray());
                Assert.Contains("plugpharma_atividades", txt);
                Assert.Contains("antes do período analisado", txt);
            }
            finally { File.Delete(p); }
        }

        [Fact]
        public void TempoEsgotado_MarcaIncompleto()
        {
            string p = Tmp(string.Concat(Enumerable.Range(0, 2000).Select(i => "2026-11-01 10:00:00 0 [Note] x " + i + "\n").ToArray()));
            try
            {
                ErrHistory h = ErrHistoryScanner.Scan(p, new FileInfo(p).Length, TimeSpan.Zero, 128);
                Assert.False(h.Complete);
            }
            finally { File.Delete(p); }
        }

        [Fact]
        public void ArquivoRealDoCliente_SeExistir()
        {
            string dir = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../../../../../clientes-teste"));
            string p = Directory.Exists(dir) ? Directory.GetFiles(dir, "old_*.err").FirstOrDefault() : null;
            if (p == null) return;
            ErrHistory h = ErrHistoryScanner.Scan(p, new FileInfo(p).Length, TimeSpan.FromMinutes(5));
            Console.WriteLine("REAL: " + h.Elapsed.TotalSeconds.ToString("0.0") + " s, " + h.BytesScanned / 1048576 + " MB, completo=" + h.Complete);
            foreach (string l in ErrHistoryScanner.Describe(h, new DateTime(2026, 10, 26))) Console.WriteLine(l);
            Assert.True(h.Complete);
            Assert.Contains(h.Tables, t => t.Table == "gerente.plugpharma_atividades");
            Assert.Contains(h.Tables, t => t.Table == "gerente.estoque_comunic");
        }
    }
}
