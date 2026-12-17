using System;
using System.Collections.Generic;
using DiagBIG.Core;
using Xunit;

namespace DiagBIG.Tests
{
    /// <summary>
    /// 1.7.5: (a) a troca do servidor/disco é decidida SÓ por Crítico/Erro de disk/Ntfs no período;
    /// (b) o que decide os casos do banco é só o .err ativo e os eventos do banco do DIA da execução.
    /// </summary>
    public class TrocaHojeTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 17, 14, 0, 0);

        static Occurrence Ev(string src, string id, string level, DateTime? t = null) => new Occurrence
        {
            Time = t ?? Now.AddDays(-3), Source = src, EventId = id, Level = level, Message = "evento", GroupKey = src + " " + id, SummaryKey = Grouping.ShortSource(src) + " " + id,
        };

        static Occurrence ErrLine(string msg, string key, DateTime? t) => new Occurrence { Time = t, Source = ".err", Level = "ERROR", Message = msg, SummaryKey = key };

        static ReportBlock Block(string tag, params Occurrence[] occ)
        {
            var b = new ReportBlock { Tag = tag, IsEvents = tag != BlockTag.Db && tag != BlockTag.Repair };
            b.Occurrences.AddRange(occ);
            return b;
        }

        static ReportData Run(Action<ReportData> setup, params ReportBlock[] blocks)
        {
            var d = new ReportData { CollectedAt = Now, ComputerName = "PC", WindowsVersion = "Windows 10 Pro", Since = Now.AddDays(-30), PeriodDays = 30 };
            var s = new ReportSection { Title = "x" };
            s.Blocks.AddRange(blocks);
            d.Sections.Add(s);
            d.Drives.Add("C: 50,0 GB livres de 200,0 GB (25%)");
            if (setup != null) setup(d);
            d.Diagnosis.AddRange(Diagnosis.Analyze(d));
            d.N1.Clear();
            d.ActionPlan.AddRange(ActionPlan.Build(d, d.N1));
            return d;
        }

        [Theory]
        [InlineData("disk", true)]
        [InlineData("Disk", true)]
        [InlineData("Ntfs", true)]
        [InlineData("Microsoft-Windows-Ntfs", true)]
        [InlineData("Microsoft-Windows-Ntfs-UBPM", true)]
        [InlineData("Ntfs-UBPM", true)]
        [InlineData("Microsoft-Windows-NtfsLog_0123456789abcdef0123456789abcdef", true)]
        [InlineData("Microsoft-Windows-NtfsLog_d96b2cd0aac43352b4764fab0b846be5", true)]
        [InlineData("NtfsLog_0123456789abcdef0123456789abcdef", true)]
        [InlineData("NtfsLog_", true)]                              // 1.7.7: qualquer Ntfs* vale
        [InlineData("Microsoft-Windows-Ntfs-OutraFonte", true)]
        [InlineData("ntfs", true)]
        [InlineData("DISK", true)]
        [InlineData("disk2", false)]
        [InlineData("MinhaNtfs", false)]
        [InlineData("volmgr", false)]
        [InlineData("storahci", false)]
        [InlineData("iaStorA", false)]
        [InlineData("Microsoft-Windows-DiskDiagnostic", false)]
        [InlineData("megasas", false)]
        [InlineData("", false)]
        public void Fontes_DoFiltroDeTroca(string provider, bool esperado)
        {
            Assert.Equal(esperado, SwapFilter.IsSource(provider));
        }

        [Theory]
        [InlineData("Crítico", true)]
        [InlineData("Erro", true)]
        [InlineData("Aviso", false)]
        [InlineData("Informação", false)]
        [InlineData(null, false)]
        public void Niveis_DoFiltroDeTroca(string level, bool esperado)
        {
            Assert.Equal(esperado, SwapFilter.IsLevel(level));
        }

        [Fact]
        public void ComputadorSaudavel_NaoMandaTrocarNemReinstalar()
        {
            var d = Run(null);
            Assert.Equal(N1Case.Nada, d.N1Kind);
            Assert.DoesNotContain(d.N1, x => x.Contains("TROCAR") || x.Contains("REINSTALAR"));
        }

        [Fact]
        public void OutrosSinais_SemCriticoOuErroDeDiskNtfs_NaoTrocam()
        {
            // SMART em atenção, 60 avisos disk 153, aviso 129, erro do volmgr/storahci, DISM com código "de disco",
            // banco recém-instalado e bad block antes do período: nada disso decide a troca.
            var disk = new List<Occurrence>();
            for (int i = 0; i < 60; i++) disk.Add(Ev("disk", "153", "Aviso"));
            disk.Add(Ev("storahci", "129", "Aviso"));
            disk.Add(Ev("volmgr", "49", "Erro"));
            disk.Add(Ev("storahci", "11", "Erro"));
            var d = Run(x =>
                {
                    x.Summary.Add(new SummaryItem { Label = "SMART", Status = CheckStatus.Atencao, Text = "previsão de falha" });
                    x.DbDataCreated = Now.AddHours(-3);
                },
                Block(BlockTag.Disk, disk.ToArray()),
                Block(BlockTag.DiskOld, Ev("disk", "7", "Erro", Now.AddDays(-75))),
                Block(BlockTag.Repair, new Occurrence { Time = Now.AddDays(-1), Source = "DISM", Message = "DISM falhou", SummaryKey = RepairLogAnalyzer.DismKey + " 0x80070570" }));
            Assert.NotEqual(N1Case.TrocarDisco, d.N1Kind);
            Assert.DoesNotContain("DISCO COM DEFEITO GRAVE", d.ActionPlan[0]);
            Assert.DoesNotContain(d.N1, x => x.Contains("TROCAR O SERVIDOR/DISCO"));
        }

        [Theory]
        [InlineData("disk", "7", "Erro")]
        [InlineData("Ntfs", "55", "Erro")]
        [InlineData("Microsoft-Windows-Ntfs", "55", "Crítico")]
        [InlineData("Microsoft-Windows-Ntfs-UBPM", "1", "Erro")]
        [InlineData("Microsoft-Windows-NtfsLog_0123456789abcdef0123456789abcdef", "2", "Crítico")]
        [InlineData("disk", "11", "Erro")]
        public void UmCriticoOuErroDeDiskNtfs_NoPeriodo_Troca(string src, string id, string level)
        {
            var d = Run(null, Block(BlockTag.Disk, Ev(src, id, level)));
            Assert.Equal(N1Case.TrocarDisco, d.N1Kind);
            Assert.StartsWith("VEREDITO: DISCO COM DEFEITO GRAVE", d.ActionPlan[0]);
            Assert.Contains(Grouping.ShortSource(src) + " " + id + " (1x)", d.N1[1]);
        }

        [Theory]
        [InlineData(BlockTag.Disk, 0, true)]
        [InlineData(BlockTag.Disk, 59, true)]
        [InlineData(BlockTag.Disk, 61, false)]     // período de 90 dias: o que passa de 60 não vale
        [InlineData(BlockTag.Disk, 85, false)]
        [InlineData(BlockTag.DiskOld, 45, true)]   // período de 30 dias: o histórico com até 60 dias vale
        [InlineData(BlockTag.DiskOld, 60, true)]
        [InlineData(BlockTag.DiskOld, 61, false)]
        [InlineData(BlockTag.DiskOld, 200, false)]
        public void Troca_SoComEventoDeAte60Dias(string tag, int diasAtras, bool troca)
        {
            var d = Run(null, Block(tag, Ev("Ntfs", "55", "Erro", Now.AddDays(-diasAtras))));
            Assert.Equal(troca, d.N1Kind == N1Case.TrocarDisco);
        }

        [Fact]
        public void EventoDeDiskSemData_NaoTroca()
        {
            var o = Ev("disk", "7", "Erro"); o.Time = null;
            var d = Run(null, Block(BlockTag.Disk, o));
            Assert.NotEqual(N1Case.TrocarDisco, d.N1Kind);
        }

        [Fact]
        public void Motivo_FalaEmUltimos60Dias()
        {
            var d = Run(null, Block(BlockTag.Disk, Ev("disk", "7", "Erro")));
            Assert.Contains("nos últimos 60 dias", d.N1[1]);
        }

        [Fact]
        public void AvisoDeDiskNtfs_NaoTroca()
        {
            var d = Run(null, Block(BlockTag.Disk, Ev("disk", "51", "Aviso"), Ev("Ntfs", "50", "Aviso")));
            Assert.NotEqual(N1Case.TrocarDisco, d.N1Kind);
        }

        [Fact]
        public void TrocaPrevaleceSobreOsOutrosCasos()
        {
            var d = Run(null, Block(BlockTag.Disk, Ev("disk", "7", "Erro")),
                              Block(BlockTag.Db, ErrLine("InnoDB: Assertion failure in ibdata1", "Assertion failure", Now.AddHours(-1))));
            Assert.Equal(N1Case.TrocarDisco, d.N1Kind);
        }

        // ---------- .err: só o dia da execução ----------

        [Fact]
        public void ErroDoBancoDeOntem_NaoMandaReinstalar()
        {
            var d = Run(null, Block(BlockTag.Db, ErrLine("InnoDB: Assertion failure in ibdata1", "Assertion failure", Now.AddDays(-1))));
            Assert.NotEqual(N1Case.Reinstalar, d.N1Kind);
            Assert.Equal(N1Case.Nada, d.N1Kind);
        }

        [Fact]
        public void ErroDoBancoDeHoje_MandaReinstalar()
        {
            var d = Run(null, Block(BlockTag.Db, ErrLine("InnoDB: Assertion failure in ibdata1", "Assertion failure", Now.AddHours(-2))));
            Assert.Equal(N1Case.Reinstalar, d.N1Kind);
        }

        [Fact]
        public void TabelaCorrompidaOntem_NaoVaiParaN2_Hoje_Vai()
        {
            const string msg = "[ERROR] InnoDB: Table `loja`.`movimento` is corrupted";
            var ontem = Run(null, Block(BlockTag.Db, ErrLine(msg, "corrupted", Now.Date.AddMinutes(-1))));
            Assert.NotEqual(N1Case.Tabelas, ontem.N1Kind);
            var hoje = Run(null, Block(BlockTag.Db, ErrLine(msg, "corrupted", Now.Date.AddMinutes(1))));
            Assert.Equal(N1Case.Tabelas, hoje.N1Kind);
        }

        [Fact]
        public void LinhaDoErrSemData_NaoDecide()
        {
            var d = Run(null, Block(BlockTag.Db, ErrLine("InnoDB: Assertion failure in ibdata1", "Assertion failure", null)));
            Assert.Equal(N1Case.Nada, d.N1Kind);
        }

        [Fact]
        public void EventoDoBancoNoWindowsDeOntem_NaoDecide()
        {
            var ev = new Occurrence { Time = Now.AddDays(-1), Source = "MariaDB", EventId = "100", Level = "Erro", Message = "InnoDB: Database page corruption on disk", SummaryKey = "MariaDB 100" };
            var d = Run(null, Block(BlockTag.DbEvents, ev));
            Assert.Equal(N1Case.Nada, d.N1Kind);
        }

        [Fact]
        public void AvisoDoN1_DizQueSoHojeDecide()
        {
            var d = Run(null, Block(BlockTag.Db, ErrLine("InnoDB: Assertion failure in ibdata1", "Assertion failure", Now.AddDays(-2))));
            Assert.Contains(d.N1, x => x.StartsWith("BANCO: só as linhas do .err ativo") && x.Contains("17/12/2026") && x.Contains("1 ocorrência"));
        }
    }
}
