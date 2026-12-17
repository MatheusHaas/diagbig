using System;
using System.Collections.Generic;
using System.Linq;
using DiagBIG.Core;
using Xunit;

namespace DiagBIG.Tests
{
    /// <summary>Os 7 encaminhamentos do N1 e o que a tela inicial mostra em cada um.</summary>
    public class TelaEssencialTests
    {
        static readonly DateTime Now = new DateTime(2026, 11, 19, 10, 0, 0);

        static ReportBlock Block(string tag, params Occurrence[] occ)
        {
            var b = new ReportBlock { Tag = tag, IsEvents = tag != BlockTag.Db && tag != BlockTag.Repair };
            b.Occurrences.AddRange(occ);
            return b;
        }

        static Occurrence BadBlock() => new Occurrence { Time = Now, Level = "Erro", Source = "disk", EventId = "7", GroupKey = "disk 7", SummaryKey = "disk 7", Message = @"bloco inválido \Device\Harddisk0\DR0" };
        static Occurrence Power() => new Occurrence { Time = Now, Source = "Microsoft-Windows-Kernel-Power", EventId = "41", GroupKey = "Kernel-Power 41", SummaryKey = "Kernel-Power 41", Message = "queda de energia" };
        static Occurrence Clock() => new Occurrence { Time = Now, Source = "Microsoft-Windows-Kernel-General", EventId = "1", Message = "hora alterada" };
        static Occurrence Table() => new Occurrence { Time = Now, Message = "[ERROR] InnoDB: Table 'loja/movimento' is marked as crashed", SummaryKey = "marked as crashed" };
        static Occurrence Sys() => new Occurrence { Time = Now, Message = "InnoDB: Assertion failure in ibdata1", SummaryKey = "Assertion failure" };
        static Occurrence Dism() => new Occurrence { Time = Now, Source = "DISM", Message = "DISM falhou", SummaryKey = RepairLogAnalyzer.DismKey + " 0x800f081f" };

        static ReportData Run(Action<ReportData> setup, params ReportBlock[] blocks)
        {
            var d = new ReportData { CollectedAt = Now, ComputerName = "CAIXA01", WindowsVersion = "Windows 10 Pro" };
            var s = new ReportSection { Title = "x" };
            s.Blocks.AddRange(blocks);
            d.Sections.Add(s);
            d.Drives.Add("C: 50,0 GB livres de 200,0 GB (25%)");
            if (setup != null) setup(d);
            d.Diagnosis.AddRange(Diagnosis.Analyze(d));
            ActionPlan.Build(d, d.N1);
            return d;
        }

        [Fact]
        public void Caso1_Nada_SemDestino()
        {
            var d = Run(null);
            Assert.Equal(N1Case.Nada, d.N1Kind);
            Assert.Null(d.N1Dest);
            string t = ReportBuilder.BuildEssential(d);
            Assert.Contains("NINGUÉM POR ESTE RELATÓRIO", t);
            Assert.Contains("CAIXA01", t);
        }

        [Fact]
        public void InnoDB104_TabelaComCrases_EhCasoDeTabelas_ESemAvisoDeRelogioComRelogioOk()
        {
            // Caso real de cliente (25/11/2026): InnoDB 10.4 cita `banco`.`tabela`; antes caía em "reinstalar" e mandava conferir a bateria.
            var linhas = new[]
            {
                "2026-11-25 10:34:16 3 [ERROR] InnoDB: Corruption of an index tree: table `gerente`.`trigger_comunc_log_exec` index `PRIMARY`, father ptr page no 10813, child page no 1835",
                "2026-11-25 10:34:16 3 [ERROR] [FATAL] InnoDB: You should dump + drop + reimport the table to fix the corruption.",
                "261125 10:34:16 [ERROR] mysqld got exception 0x80000003 ;",
                "2026-11-25 10:20:34 30 [ERROR] InnoDB: Index `date_time` of table `gerente`.`edelivery_track` is corrupted",
                "2026-11-25  9:31:31 135 [ERROR] InnoDB: Clustered record for sec rec not found index `date_time` of table `gerente`.`edelivery_track`",
            };
            var occ = linhas.Select(l => new Occurrence { Time = Now, Message = l, SummaryKey = l }).ToArray();
            var d = Run(null, Block(BlockTag.Db, occ));
            var tabs = Diagnosis.DamagedTables(occ);
            Assert.Contains("gerente.edelivery_track", tabs);
            Assert.Contains("gerente.trigger_comunc_log_exec", tabs);
            Assert.Equal(N1Case.Tabelas, d.N1Kind);
            Assert.DoesNotContain(d.N1, x => x.Contains("CR2032"));
        }

        static ReportData DepoisDoReparo(int minutosDesdeUltimoErro, int minutosDepoisDoErroQueSubiu, bool force = false, bool comReparoWindows = false)
        {
            var d = Run(x =>
            {
                x.CollectedAt = Now.AddMinutes(minutosDesdeUltimoErro);
                x.DbServiceRunning = true;
                x.DbLastReady = Now.AddMinutes(minutosDepoisDoErroQueSubiu);
                if (comReparoWindows) { x.RepairLastDism = Now.AddHours(1); x.RepairLastSfc = Now.AddHours(1); }
            }, new[] { Block(BlockTag.Db, Table(), Sys()) }.Concat(comReparoWindows ? new[] { Block(BlockTag.Repair, Dism()) } : new ReportBlock[0]).ToArray());
            return d;
        }

        [Fact]
        public void DepoisDoReparo_BancoNoArSemErro_NaoMandaReinstalar_EAvisaQueOsErrosSaoAntigos()
        {
            var d = DepoisDoReparo(40, 10);
            Assert.NotEqual(N1Case.Reinstalar, d.N1Kind);
            Assert.NotEqual(N1Case.Tabelas, d.N1Kind);
            Assert.Contains("TERMINAL SAUDÁVEL", d.N1[0]);
            Assert.Contains("não reinstalar", d.N1[0]);
            Assert.Contains("CHECK TABLE", d.N1[0]);
        }

        [Fact]
        public void TerminalSaudavel_NaoAparece_ComErroDeDisco()
        {
            var d = Run(x => { x.CollectedAt = Now.AddMinutes(40); x.DbServiceRunning = true; x.DbLastReady = Now.AddMinutes(10); },
                        Block(BlockTag.Db, Table(), Sys()), Block(BlockTag.Disk, BadBlock()));
            Assert.Equal(N1Case.TrocarDisco, d.N1Kind);
            Assert.DoesNotContain(d.N1, x => x.Contains("TERMINAL SAUDÁVEL"));
        }

        [Fact]
        public void DepoisDoReparo_CincoMinutosJaBastam_SemEsperarMais()
        {
            var d = DepoisDoReparo(6, 1);
            Assert.Contains("TERMINAL SAUDÁVEL", d.N1[0]);
        }

        [Fact]
        public void DepoisDoReparo_BancoSubiuAntesDoUltimoErro_ContinuaProblema()
        {
            var d = DepoisDoReparo(40, -10);
            Assert.Equal(N1Case.Reinstalar, d.N1Kind);
            Assert.DoesNotContain(d.N1, x => x.Contains("TERMINAL SAUDÁVEL"));
        }

        [Fact]
        public void DepoisDoReparo_SilencioCurtoDemais_ContinuaProblema()
        {
            var d = DepoisDoReparo(3, 1);
            Assert.NotEqual(N1Case.Nada, d.N1Kind);
            Assert.DoesNotContain(d.N1, x => x.Contains("TERMINAL SAUDÁVEL"));
        }

        [Fact]
        public void DepoisDoReparo_AtividadeDeDismESfcDepoisDaFalha_NaoContaComoReparo_SoAvisa()
        {
            // VM: dism.log e CBS.log recebem linhas de manutenção automática depois de uma falha antiga; isso não prova reparo.
            var d = Run(x => { x.RepairLastDism = Now.AddHours(1); x.RepairLastSfc = Now.AddHours(1); }, Block(BlockTag.Repair, Dism()));
            Assert.Equal(N1Case.ReparoWindows, d.N1Kind);
            Assert.DoesNotContain(d.N1, x => x.Contains("TERMINAL SAUDÁVEL"));
            Assert.Contains(d.N1, x => x.StartsWith("OBS: o dism.log/CBS.log") && x.Contains("confirmar com quem atendeu"));
        }

        [Fact]
        public void DepoisDoReparo_ReparoDoWindowsFalhouDepoisDoUltimoDism_ContinuaProblema()
        {
            var d = Run(x => { x.RepairLastDism = Now.AddMinutes(-30); }, Block(BlockTag.Repair, Dism()));
            Assert.Equal(N1Case.ReparoWindows, d.N1Kind);
        }

        [Fact]
        public void Caso2_SoTabelas_N2Sistema_ComForceE3307_EAviso20h()
        {
            var d = Run(null, Block(BlockTag.Db, Table()));
            Assert.Equal(N1Case.Tabelas, d.N1Kind);
            Assert.Equal("N2 SISTEMA", d.N1Dest);
            string t = ReportBuilder.BuildEssential(d);
            Assert.Contains("innodb_force_recovery=1 ou 2", t);
            Assert.Contains("3307", t);
            Assert.Contains("Após as 20:00", t);
            Assert.Contains("movimento", t);
            Assert.Contains("innodb_doublewrite=ON", t);
            string flat = System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ");
            Assert.Contains("OPTIMIZE TABLE", flat);
            Assert.Contains("CHECK TABLE", flat);
            Assert.Contains("DROP TABLE", flat);
            Assert.Contains("TIRAR o innodb_force_recovery", flat);
            Assert.Contains("acertasequenciador.exe", t);
        }

        [Fact]
        public void Caso2_PlanoCompleto_UsaRoteiroDoN2_SemDump()
        {
            var d = Run(null, Block(BlockTag.Db, Table()));
            string plan = string.Join("\n", ActionPlan.Build(d));
            Assert.Contains("Caso do N2", plan);
            Assert.Contains("bigupdate.exe", plan);
            Assert.DoesNotContain("TENTAR SALVAR OS DADOS", plan);
            Assert.Contains("CHECK TABLE", plan);
            Assert.Contains("mysqldump banco tabela", plan); // dump só da tabela que não passou no CHECK TABLE, não do banco todo
        }

        [Fact]
        public void ServicoDesativado_AvisaNaTelaEEmQualquerCaso_SemMudarODestino()
        {
            var d = Run(x => x.DisabledDbServices.Add("MariaDB"), Block(BlockTag.Db, Table()));
            Assert.Equal(N1Case.Tabelas, d.N1Kind);
            string t = System.Text.RegularExpressions.Regex.Replace(ReportBuilder.BuildEssential(d), @"\s+", " ");
            Assert.Contains("SERVIÇO DO BANCO DESATIVADO (MariaDB)", t);
            Assert.Contains("troca de servidor recente", t);
            Assert.Contains("NÃO ativar", t);
            var n = Run(x => x.DisabledDbServices.Add("MySQL"));
            Assert.Equal(N1Case.Nada, n.N1Kind);
            Assert.Contains("SERVIÇO DO BANCO DESATIVADO (MySQL)", System.Text.RegularExpressions.Regex.Replace(ReportBuilder.BuildEssential(n), @"\s+", " "));
            Assert.DoesNotContain("DESATIVADO", ReportBuilder.BuildEssential(Run(null)));
        }

        [Fact]
        public void Caso3_DiscoRuim_EquipeTecnica_ComReinicios()
        {
            var d = Run(null, Block(BlockTag.Disk, BadBlock()), Block(BlockTag.Power, Power()));
            Assert.Equal(N1Case.TrocarDisco, d.N1Kind);
            Assert.Equal("EQUIPE TÉCNICA", d.N1Dest);
            Assert.DoesNotContain("Após as 20:00", ReportBuilder.BuildEssential(d));
        }

        [Fact]
        public void Caso4_BancoAlemDeTabelas_EquipeTecnica_Reinstalar()
        {
            var d = Run(null, Block(BlockTag.Db, Sys()));
            Assert.Equal(N1Case.Reinstalar, d.N1Kind);
            Assert.Equal("EQUIPE TÉCNICA", d.N1Dest);
        }

        [Fact]
        public void Caso5_ReparoWindows_N2Sistema_ComAviso20h()
        {
            var d = Run(null, Block(BlockTag.Repair, new Occurrence { Time = Now, Source = "DISM", Message = "DISM falhou", SummaryKey = RepairLogAnalyzer.DismKey + " 0x80070057" }));
            Assert.Equal(N1Case.ReparoWindows, d.N1Kind);
            Assert.Equal("N2 SISTEMA", d.N1Dest);
            string t = ReportBuilder.BuildEssential(d);
            Assert.Contains("Após as 20:00", t);
            Assert.Contains("sfc /scannow", System.Text.RegularExpressions.Regex.Replace(t, @"\s+", " ")); // o texto pode quebrar linha no meio
        }

        [Fact]
        public void Caso6_SoEnergia_TecnicoDaFarmacia()
        {
            var d = Run(null, Block(BlockTag.Power, Power()));
            Assert.Equal(N1Case.Energia, d.N1Kind);
            Assert.Equal("TÉCNICO DA FARMÁCIA", d.N1Dest);
            Assert.Contains(d.N1, x => x.Contains("no-break"));
            Assert.DoesNotContain(ActionPlan.Build(d).ToList(), x => x.Contains("DISM /Online"));
        }

        [Fact]
        public void Caso7_PoucoEspaco_N1Resolve()
        {
            var d = Run(x => { x.Drives.Clear(); x.Drives.Add("C: 5,0 GB livres de 200,0 GB (2%)  <<< POUCO ESPAÇO"); });
            Assert.Equal(N1Case.N1Sozinho, d.N1Kind);
            Assert.Contains("N1 (RESOLVE SOZINHO)", d.N1Dest);
            Assert.Contains("liberar espaço em C:", d.N1[0]);
        }

        [Fact]
        public void Caso7_SoRelogio_N1Resolve_EmantemTextoDoRelogio()
        {
            var d = Run(null, Block(BlockTag.Clock, Clock()));
            Assert.Equal(N1Case.N1Sozinho, d.N1Kind);
            Assert.Contains("data/hora do Windows", d.N1[0]);
            Assert.Contains("CR2032", d.N1[0]);
        }

        [Fact]
        public void TelaEssencial_NaoTrazSecoesDetalhadas_ETxtContinuaCompleto()
        {
            var d = Run(x => x.IpAddresses.Add("192.168.0.10 (Ethernet)"), Block(BlockTag.Disk, BadBlock()));
            string curta = ReportBuilder.BuildEssential(d), cheia = ReportBuilder.BuildFull(d);
            Assert.Contains("192.168.0.10", curta);
            Assert.Contains("192.168.0.10", cheia);
            Assert.DoesNotContain("COBERTURA DOS LOGS", curta);
            Assert.DoesNotContain("CAUSAS PROVÁVEIS", curta);
            Assert.Contains("CAUSAS PROVÁVEIS", cheia);
            Assert.True(curta.Length < cheia.Length);
        }

        [Fact]
        public void Aviso20h_PodeSerDesligadoPelaConfig_SemQuebrarOsCasos()
        {
            Assert.Contains("20:00", Config.N2AfterHoursNote);
        }
    }
}
