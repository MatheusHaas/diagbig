# DiagBIG

Coletor de logs de **disco**, **reinícios/energia** e **banco MySQL/MariaDB** para o suporte. Um único `.exe` para Windows: o N1 abre no PC do cliente, espera alguns segundos e cola o resumo no caso.

> A **coleta é somente leitura**: não altera nada no Windows, nos serviços, no log de eventos nem no banco, e não conecta no MySQL. Só o menu **Ferramentas** (Manutenção do banco, Reparar WMI, chkdsk, Testar memória) altera algo, sempre depois de pedir confirmação.

---

## Como executar (mini manual)

1. **Baixe** o `DiagBIG-v<versão>.zip` em [Releases](../../releases) e extraia. O zip traz só o `DiagBIG.exe` e o `MANUAL-DiagBIG.txt` (ou compile, veja abaixo).
2. **Copie** o `DiagBIG.exe` para qualquer pasta do PC do cliente e dê **dois cliques**. Aceite o pedido de administrador (UAC).
3. **Espere** a coleta, que começa sozinha e leva poucos segundos.
4. **Leia o RESUMO** no topo do texto. Cada linha mostra um de três estados:
   - `OK`: verificado e nada encontrado;
   - `ATENÇÃO`: encontrou algo, com quantidade e data da última ocorrência;
   - `NÃO VERIFICADO`: não deu para verificar, com o motivo escrito.
5. A tela abre só com o **essencial** (1.7.0): QUEM ACIONAR, PARA O N1, identificação (PC, IP, Windows), sistema operacional, unidades e um bloco curto do caso. **Mostrar relatório completo** troca pela versão inteira (o TXT salvo é sempre o completo). **Copiar tela** copia o que está visível; **Copiar resumo** (até 3.500 caracteres, para o comentário do caso) e **Copiar tudo** (para o N2) continuam.

| Botão / opção | O que faz |
|---|---|
| Período 7 / 30 / 90 dias + **Coletar novamente** | Refaz a coleta com outro período (padrão: 30) |
| **Mostrar relatório completo / só o essencial** | Alterna a tela entre o essencial do caso (`ReportBuilder.BuildEssential`) e o relatório inteiro |
| **Abrir TXT** / **Abrir pasta** | Abre o relatório salvo / a pasta com ele selecionado |
| **Ajuda (F1)** | Manual do N1 dentro do programa |
| **Ferramentas > Manutenção do banco** (1.7.1) | Caso "só tabelas" (N2): ajusta o `my.ini` (force 1 ou 2, doublewrite ON, flush 1) numa **porta de manutenção** (3307, ou a próxima livre se o cliente já usa a 3307), reinicia o serviço e observa 30 s. Aplicar o force pede duas confirmações (a segunda é digitar o nome do PC). Guarda o `my.ini` original e tem botão para restaurar. Para compilar sem ele: `-p:ForceMaint=0` |
| `DiagBIG.exe --sem-janela [--dias 7\|30\|90]` | Gera só o TXT e sai (automação; código 0 = gravou) |

O relatório vai para `DiagBIG_relatorios\DiagBIG_<PC>_<aaaaMMdd_HHmmss>.txt`, ao lado do .exe (ou na Área de Trabalho). Ficam os 10 mais recentes de cada PC.

**Requisito:** .NET Framework 4.x, presente do Windows 7 SP1 (com .NET 4 instalado) ao Windows 11, que já traz o 4.8.

| Windows Server | Situação |
|---|---|
| 2012 / 2012 R2 / 2016 / 2019 / 2022 / 2025 | Funciona direto (já tem .NET 4.5+) |
| 2008 / 2008 R2 SP1 | Funciona com .NET 4.x instalado |
| 2003 / 2003 R2 | Não recomendado: a API do log de eventos (Vista+) não existe; só o `.err` e o SMART funcionam |
| Server Core | Sem janela; usar `--sem-janela` (não testado) |

### Compilar (Ubuntu ou qualquer SO com .NET SDK 8)

```bash
dotnet test                                          # 213 testes da lógica (net8.0)
dotnet build src/DiagBIG/DiagBIG.csproj -c Release   # gera src/DiagBIG/bin/Release/net40/DiagBIG.exe
```

Não precisa de Windows, Visual Studio nem Mono: as referências do .NET Framework vêm do pacote `Microsoft.NETFramework.ReferenceAssemblies`.

---

## Por que existe

No suporte, a pergunta "o banco corrompeu por quê?" costuma ter três suspeitos: **disco falhando**, **queda de energia ou desligamento forçado** e **erro no próprio MySQL/MariaDB**. Coletar isso por acesso remoto, abrindo o Visualizador de Eventos, filtrando fontes e procurando o `.err` certo, leva tempo e depende de quem faz. O DiagBIG faz a mesma coleta sempre do mesmo jeito e devolve um texto pronto para colar no caso. Também ajuda quando o cliente diz que "não desligou o PC".

## Fluxo

```mermaid
flowchart LR
    A[Abrir DiagBIG.exe<br/>UAC: administrador] --> B[Coleta em segundo plano]
    B --> C1[Log Sistema<br/>disco / NTFS]
    B --> C2[WMI<br/>SMART]
    B --> C3[Log Sistema<br/>liga/desliga, energia, tela azul]
    B --> C4[Registro<br/>serviços MySQL/MariaDB]
    C4 --> D[my.ini → datadir → .err]
    D --> E[.err: últimos 10 MB<br/>filtro por padrões e período]
    B --> C5[Logs Aplicativo e Sistema<br/>crash e serviço do banco]
    C1 & C2 & C3 & E & C5 --> F[RESUMO<br/>OK / ATENÇÃO / NÃO VERIFICADO]
    F --> G[TXT UTF-8 + janela<br/>Copiar resumo / tudo]
```

Cada parte roda isolada: se uma falhar (sem permissão, log inexistente, WMI quebrado), ela vira `NÃO VERIFICADO` com o motivo e as outras seguem.

---

## Cada ponto, em detalhe

### 1. Disco / NTFS (log Sistema)

Equivale a "Filtrar log atual" no Visualizador de Eventos, só que automático.

- `EventLogReader` com **XPath filtrando nível e período na própria consulta**, sem ler o log inteiro.
- **Crítico + Erro** de qualquer fonte cujo nome **contenha** `disk`, `ntfs`, `volmgr`, `atapi`, `storahci`, `stornvme` ou `iastor`, ou os drivers de **controladora RAID de servidor**: `megasas`/`percsas` (Dell PERC, LSI MegaRAID), `hpcisss`/`hpsamd` (HP Smart Array), `smartpqi` (HPE/Microsemi), `lsi_sas`, `arcsas` (Adaptec) e `arcmsr` (Areca). O XPath do log de eventos não tem `contains()`, então a fonte é filtrada no código.
- **Avisos** da fonte `disk` com IDs **51, 52 e 153**, e o aviso **129 ("Reset to device")** de qualquer uma dessas fontes, que é o sinal clássico de disco travando atrás de uma controladora.
- **RAID explícito no cabeçalho** (`RAID: SIM / NÃO / NÃO VERIFICADO`), a partir de `Win32_SCSIController` (nome e driver) e dos modelos em `Win32_DiskDrive` (ex.: `DELL PERC H730 ... Disk Device`, `HP LOGICAL VOLUME`). Os drivers `lsi_sas`, `arcsas` e `iaStor` também servem a controladoras sem RAID (VMware, Intel RST em AHCI), então só contam se o nome da controladora disser RAID.
- **Sistema operacional** (cabeçalho): detecta Windows Server × Windows cliente e mostra só o que vale para o tipo: edição, Server Core, fim do suporte da versão, edição de **avaliação** (Evaluation, que desliga sozinha após o prazo), reinício pendente e inicialização rápida (só cliente).
- **Banco que não sobe**: InnoDB abortando na inicialização vira a primeira causa provável, com as tabelas corrompidas e o passo a passo (`innodb_force_recovery`, dump). O lixo binário/hexadecimal que o InnoDB despeja no `.err` é descartado.
- **SMART** via WMI (`root\wmi`, `MSStorageDriver_FailurePredictStatus`): `PredictFailure = True` → ATENÇÃO. Em VM, RAID e alguns NVMe não há suporte → `NÃO VERIFICADO`, sem quebrar; com RAID, o texto aponta a ferramenta da controladora (OpenManage/iDRAC, HPE SSA/iLO, MegaRAID Storage Manager). Também lista modelo e status dos discos (`Win32_DiskDrive`). Quando o SMART clássico não existe (típico em NVMe), cai para os **contadores de confiabilidade** (`root\Microsoft\Windows\Storage`: `MSFT_PhysicalDisk` + `MSFT_StorageReliabilityCounter`): saúde ≠ Saudável, desgaste ≥ 80 %, temperatura ≥ 70 °C ou erros não corrigidos → ATENÇÃO.
- **`volmgr` 46/161/162** (falha ao gravar o despejo de memória) **não** entram em DISCO: são consequência de tela azul. O bloco diz quantos foram ignorados.

### 2. Reinícios e desligamentos

Uma consulta ao log Sistema alimenta dois blocos.

**Desligamentos inesperados** (deixam o resumo em ATENÇÃO):

| Evento | Significado |
|---|---|
| Kernel-Power **41** | Reiniciou sem desligar corretamente. O DiagBIG **interpreta os dados do evento**: `BugcheckCode ≠ 0` → **tela azul** (com o código); `PowerButtonTimestamp ≠ 0` → **botão de energia segurado**; tudo zerado → **provável queda/corte de energia, reset ou travamento** |
| EventLog **6008** | "O desligamento anterior às HH:MM foi inesperado": dá o horário da queda |
| BugCheck **1001** | Tela azul registrada |

O código da tela azul é **traduzido** (tabela em `Core/Bugchecks.cs`), com o suspeito mais comum: `0x1A MEMORY_MANAGEMENT` → RAM; `0x7A` → disco; `0xD1` → driver, etc.

### 2b. Memória RAM e hardware (possíveis causadores)

Eventos **WHEA-Logger** (erro de hardware: RAM, CPU, PCIe), **MemoryDiagnostics-Results 1102** (o teste de memória do Windows achou erros) e **Resource-Exhaustion-Detector 2004** (pouca memória virtual), mais a lista de pentes (`Win32_PhysicalMemory`) com aviso de pentes diferentes.

### 2d. Avisos do `my.ini`

O DiagBIG lê do `my.ini` (seções `[mysqld]`/`[mariadb]`...) e avisa, no bloco do banco, no resumo e em CAUSAS PROVÁVEIS: `innodb_doublewrite=OFF` (sem proteção contra página rasgada em queda de energia, tela azul, hardware ruim ou crash), `innodb_flush_log_at_trx_commit` 0 ou 2 (perde ~1 s de transações confirmadas numa queda) e `innodb_force_recovery` > 0 (banco em modo de recuperação: só para manutenção/dump e com a porta do banco trocada, para o sistema não conectar). Se o relatório já achou queda de energia, tela azul, erro de hardware ou de disco, o aviso cita isso. Lógica em `Core/DbConfigWarnings.cs`.

### 2c. Causas prováveis

Quando o `.err` traz **erro de memória do banco** (`ROW_PREBUILT_FETCH_MAGIC_N`, `Out of memory`, `got signal 11`), entra também um **PROCEDIMENTO**: se persistir mesmo com `innodb_force_recovery=2` e `OPTIMIZE` completo, **reinstalar o MariaDB com a equipe de serviços** (dump em manutenção com a porta trocada, reinstalar, restaurar) é uma opção; `REPAIR`/`OPTIMIZE` não resolvem porque o problema não está numa tabela.


**ONDE ESTÁ O PROBLEMA** (`Core/Diagnosis.cs`, 1.6.0) vem antes das causas e separa, com veredito PROVÁVEL / POSSÍVEL / sem indício e o que fazer: só tabela(s) (lista `banco.tabela`; não precisa reinstalar), arquivos do banco (ibdata1, redo log, dicionário; dump + reinstalar), motor do banco (bug/MAGIC_N), espaço/E-S/arquivo bloqueado por antivírus, hardware (RAM, disco, energia), Windows Server em avaliação e serviço/instalação/my.ini. A primeira linha dá o encaminhamento mais provável. Só enxerga o que está nos logs.

**Desde a 1.7.5**, a troca do disco/servidor sai só pelo filtro do `Core/SwapFilter.cs` (Crítico/Erro de `disk`/`Ntfs` com até 60 dias, 1.7.6) e os casos do banco olham só o `.err` de hoje (`Core/DbToday.cs`); as regras de disco e de banco descritas a seguir são o histórico das versões anteriores. **PARA O N1** (início do relatório, `Core/ActionPlan.cs`, 1.6.3): uma ação só (N2: force até 2 + reparar/recriar tabela + DISM/SFC; equipe técnica: reinstalar no mesmo terminal ou trocar servidor/disco). **O QUE FAZER** (`Core/ActionPlan.cs`, 1.6.2) vem depois: disco com defeito grave (bad block, NTFS 55/98, SMART, muito `disk 153`) = trocar disco/servidor, sem reinstalar no mesmo; sem isso = salvar dados, testar RAM, `chkdsk /scan`, DISM, SFC e só então reinstalar. Se o banco falhou ao subir mas o serviço está rodando, a causa 1 diz isso (não "banco não sobe"). Bloco **REPARO DO WINDOWS** (`Core/RepairLogAnalyzer.cs`): lê `dism.log` e `CBS.log` (DISM/SFC já rodados): falha de reparo + evento de disco = trocar o disco; sem evento de disco = DISM com `/Source` de ISO, depois reinstalar. Botão **Verificar disco** (`UI/ChkdskForm.cs`, `Core/ChkdskScan.cs`): `chkdsk /scan` só leitura por disco fixo, grava `DiagBIG_chkdsk_*.txt`; pede confirmação se o relatório já indica disco com defeito grave. Veredito (1.6.6): bad block só conta nos últimos 3 meses (`Config.BadBlockRecentDays`) e mostra o ID do disco; bloco **RELÓGIO** (`BlockTag.Clock`, Kernel-General 1 com salto de 1 dia ou mais) avisa bateria da placa-mãe/data errada; o N1 dos casos 2, 3 e 4 avisa que `innodb_doublewrite` deve estar ON e `innodb_flush_log_at_trx_commit=1` e reiniciar o serviço após o reparo. Disco (1.6.5): `Core/DiskTarget.cs` escreve "Unidade: ..." nos eventos de disco (letra, `\\Device\\HarddiskVolumeN`, disco físico, `RaidPort`; "volume ??" é dito como não informado e, com disco físico único, vira "o evento é desse disco"); bloco **HISTÓRICO DE DISCO/NTFS ANTES DO PERÍODO** (Crítico/Erro de disk/Ntfs etc. mais antigos que o período, `BlockTag.DiskOld`): bad block antigo conta como defeito grave no veredito. 1.6.8: o RESUMO de desligamentos conta incidentes (6008 + Kernel-Power 41 do mesmo momento = 1); DISM com origem não encontrada ou parâmetro incorreto (`RepairLogAnalyzer.OnlyNonDisk`) não prova defeito de disco; eventos de disco mostram "Disco N = modelo, unidades" (`DiskTarget`, `SystemInfo.DiskMap` via `Win32_LogicalDiskToPartition`); só a unidade do banco e a C: geram POUCO ESPAÇO e volume com menos de 1 GB é ignorado; banco com menos de 7 dias já corrompendo (`Core/RecentInstall.cs`, data do `ibdata1`) aponta disco/RAM e, com evento de disco, manda trocar o disco. 1.7.0: tela inicial só com o essencial por caso (`N1Case` em `Core/Models.cs`, decidido em `ActionPlan`): N2 sistema (tabelas com force 1/2 e porta 3307; reparo DISM/SFC), equipe técnica (trocar disco; reinstalar), técnico da farmácia (energia), N1 resolve (pouco espaço, data/hora) ou ninguém; mostra IP; o aviso "após as 20:00, equipe técnica" é `Config.N2AfterHoursNote` (vazio = some). Em `--sem-janela` grava também `<TXT>.essencial` para o simulador (`simulador/casos.ps1`, opção N). Botão **Testar memória** (1.6.4, `UI/MainForm.cs`): avisa que precisa reiniciar e abre o `mdsched.exe`; o relatório ganha a linha "Último teste de memória do Windows" (eventos 1101 sem erro / 1102 com erro).

`Core/Hypotheses.cs` cruza tela azul, memória/WHEA, disco, energia e `.err` e imprime **CAUSAS PROVÁVEIS** logo após o RESUMO (e no texto curto). Ex.: tela azul `0x1A` + banco corrompido/caindo → "possível causa: RAM defeituosa, não confirmada; testar a memória ANTES de restaurar o banco". O relatório avisa que qualquer uma das causas listadas pode ser a origem. Também aponta disco, driver, queda de energia, botão de energia, banco em loop de crash e pouco espaço. É indício, não prova.

**Linha do tempo de liga/desliga** (mais recente primeiro): `6005` ligou, `6006` desligou corretamente, `User32 1074` reinício/desligamento **solicitado, com usuário, processo e motivo** (ex.: Windows Update), `Kernel-Power 42` suspensão, `Power-Troubleshooter 1` voltou da suspensão. No resumo vira a linha `LIGA/DESLIGA`: inicializações, desligamentos corretos, solicitados, inesperados e "ligado desde" (`Win32_OperatingSystem.LastBootUpTime`).

> Com a Inicialização Rápida do Windows 8/10/11, "Desligar" vira hibernação e não gera 6005/6006. O relatório avisa isso.

### 3. Banco: achar o serviço e o `.err`

Funciona com **MariaDB**, **MySQL 5.x/8** (ex.: MySQL 5.1 em Arquivos de Programas) e **MySQL 4** (ex.: `C:\mysql`). O nome do serviço não importa.

1. Varre `HKLM\SYSTEM\CurrentControlSet\Services` e pega todo serviço cujo **executável do `ImagePath`** seja `mysqld.exe`, `mariadbd.exe` ou os do MySQL 4 (`mysqld-nt.exe`, `mysqld-max-nt.exe`, `mysqld-max.exe`, `mysqld-opt.exe`), com ou sem `.exe`. Pode haver mais de um.
2. Para cada serviço mostra nome, status (rodando/parado), tipo de inicialização e ImagePath.
3. Descobre o `.err`:

| Situação | Regra |
|---|---|
| `--defaults-file` no ImagePath (com ou sem aspas, `/` ou `\`) | Lê **só** esse arquivo, como o MySQL |
| Sem `--defaults-file` | Lê **todos** que existirem, na ordem do MySQL no Windows, e o último prevalece: `%WINDIR%\my.ini`/`my.cnf` (comum no MySQL 4), `C:\my.ini`/`my.cnf`, pasta base (pai da `bin`) e `data` |
| Seções lidas | `[mysqld]`, `[mariadb]`, `[mariadbd]`, `[server]` e variações com versão (`[mysqld-5.5]`, `[mariadb-10.4]`) |
| Chaves | `datadir`, `basedir`, `log-error` / `log_error` (aceita `-` e `_`, prefixo `loose-`, aspas, `\\`) |
| `log-error` relativo | Relativo à `datadir` |
| `log-error` sem extensão | Acrescenta `.err` |
| `log-error` não definido | `datadir\NOMEDOPC.err`; se não existir, `datadir\mysql.err` (padrão do MySQL 4) |
| Arquivo esperado não existe | Usa o `.err` **modificado mais recentemente** da datadir **e avisa qual leu** |

4. **Varredura de reserva**, sem busca recursiva, quando não há serviço ou o `.err` do serviço não foi achado. Em todas as unidades fixas procura `Program Files[ (x86)]\MariaDB*\data`, `Program Files\MySQL\MySQL Server*\data`, `ProgramData\MySQL\MySQL Server*\data` e **qualquer pasta na raiz da unidade** cuja `data` tenha a subpasta de sistema `mysql` (presente em toda datadir MySQL/MariaDB), seja qual for o nome da pasta.
5. O TXT diz como cada `.err` foi achado: **"pelo serviço X"** ou **"por varredura (sem serviço)"**.

**Caso real tratado:** o suporte renomeia o `.err` para `old_PC.err` com o banco rodando. O MariaDB continua gravando no arquivo renomeado até o serviço reiniciar. O DiagBIG lê o `old_`, avisa ("lido old_PC.err porque PC.err não existe") e, depois do reinício, avisa que existe "outro .err alterado no período, NÃO lido".

### 4. Leitura e filtro do `.err`

- Abre com `FileShare.ReadWrite | FileShare.Delete`: **não trava o banco**.
- Lê só os **últimos 10 MB** (há clientes com `.err` de centenas de MB) e descarta a primeira linha, que vem cortada.
- Encoding: tenta **UTF-8 estrito**; se houver byte inválido, usa **Windows-1252**.
- Datas no começo da linha, nos três formatos:

| Versão | Formato | Observação |
|---|---|---|
| MySQL 4 / 5.1 / 5.5 | `141022 10:00:00` / `141022  9:05:03` | Hora com 1 dígito; no MySQL 4 as linhas não têm `[ERROR]`, e os padrões pegam pelo texto |
| MariaDB | `2024-01-01 10:00:00` | Hora local |
| MySQL 8 | `2024-01-01T10:00:00.123456Z` | **UTC → convertido para hora local**; aceita também `-03:00` |

- Linha sem data **herda a data da anterior**. Linhas antes da primeira data (início cortado) são ignoradas, a menos que o arquivo não tenha data nenhuma.
- **Padrões** (sem diferenciar maiúsculas, lista editável): `[ERROR]`, `[FATAL]`, `corrupt`, `crashed`, `marked as crashed`, `Assertion failure`, `got exception`, `got signal`, `hit a bug`, `innodb_force_recovery`, `Database page corruption`, `Incorrect key file`, `Got error 1…` (126/127/134/145), `Operating system error`, `Out of memory`, `Aborting`, `crash recovery`, `Can't open`, `Unable to lock`, `No space left`, `Disk full`.
- No resumo, cada linha conta pelo **padrão mais específico** que casou (ex.: `marked as crashed` em vez de `[ERROR]`).
- **Crash** (`got exception`, `Assertion failure`, `got signal`): anexa as **~15 linhas seguintes** (stack/contexto). Para antes de uma linha datada mais de 1 minuto depois, e as linhas seguintes continuam sendo analisadas: nada é engolido.
- Agrupamento por **mensagem normalizada** (sem data, sem thread id, números longos e hex viram `#`).
- O cabeçalho informa **até quando a leitura alcança** ("leitura do .err cobre desde dd/mm/aaaa") e avisa se os 10 MB não chegam ao início do período.

### 5. Eventos do banco no Windows

- **Aplicativo:** Erro/Crítico de fontes contendo `mysql` ou `mariadb`, e `Application Error` 1000 que cite `mysqld.exe`/`mariadbd.exe` (crash do processo).
- **Sistema:** `Service Control Manager` 7000, 7009, 7023, 7024, 7031 e 7034 que citem algum serviço do banco (pelo nome ou nome de exibição): parou inesperadamente ou não iniciou.

### 6. O relatório (TXT)

- UTF-8 **com BOM** e quebras `\r\n`, para abrir certo no Bloco de Notas antigo.
- **Cabeçalho:** identificação (PC, Windows real com build, inclusive Windows 11; coleta, período, ligado desde, arquivo), unidades com espaço livre (marca "POUCO ESPAÇO"), cobertura dos logs ("log cobre desde…", com aviso se não cobre o período), aviso de **log limpo** (Eventlog 104) e cobertura de cada `.err`.
- **RESUMO** logo depois, uma linha por item. **Nunca mostra OK quando não deu para verificar.**
- **Seções numeradas**, cada bloco com **AGRUPAMENTO**: cada tipo de erro aparece uma vez, com a contagem, os **horários** em que ocorreu (agrupados por dia; os 12 mais recentes) e um exemplo da mensagem. Reinícios/desligamentos também saem agrupados, sem repetir o que já está nos desligamentos inesperados. Sem nada no período, escreve "Nenhuma ocorrência encontrada no período" para o N1 não achar que falhou.

Trecho de exemplo (dados fictícios):

```text
RESUMO
------
  DISCO: ATENÇÃO — 3 eventos (disk 7: 3x), último em 10/11/2026 14:32
  SMART: NÃO VERIFICADO — SMART não suportado neste PC (comum em VM, RAID e alguns NVMe)
  DESLIGAMENTOS INESPERADOS: ATENÇÃO — 2 eventos (EventLog 6008: 1x, Kernel-Power 41: 1x), último em 10/11/2026 08:02
  LIGA/DESLIGA: ATENÇÃO — 1 inicialização, 1 desligamento correto, 1 solicitado(s) (User32 1074), 1 inesperado; ligado desde 10/11/2026 08:01
  BANCO (MariaDB): ATENÇÃO — 12 ocorrências (marked as crashed: 2x, Aborting: 1x, ...), última em 08/11/2026 02:14
  EVENTOS DO BANCO NO WINDOWS: OK — nenhuma ocorrência no período

==============================================================================
  2. REINÍCIOS E DESLIGAMENTOS
==============================================================================

>>> DESLIGAMENTOS INESPERADOS (KERNEL-POWER 41, EVENTLOG 6008, TELA AZUL)
[10/11/2026 08:01:50] Microsoft-Windows-Kernel-Power ID 41
    Interpretação: sem tela azul e sem botão de energia: provável QUEDA/CORTE DE ENERGIA, reset ou travamento total

>>> LIGA/DESLIGA AGRUPADO (MAIS RECENTE PRIMEIRO)
     1x  LIGOU (Windows iniciou) (EventLog 6005)
          horários: 10/11 08:02
     1x  DESLIGOU CORRETAMENTE (EventLog 6006)
          horários: 08/11 22:00
     1x  DESLIGAR/REINICIAR SOLICITADO (User32 1074)
          horários: 08/11 22:00
          08/11/2026 22:00: usuário CAIXA01\caixa; processo winlogon.exe; tipo: reiniciar;
          motivo: Outro (planejado); comentário: teste
```

### 7. A janela

- Uma janela só, **montada 100% em código** (sem Designer e sem `.resx`, para compilar no Linux sem dor).
- A coleta roda numa **thread em segundo plano**: a janela não trava, e a barra de status mostra a etapa atual.
- Caixa de texto grande, somente leitura, fonte monoespaçada (Consolas).
- "Copiar" usa `Clipboard.SetDataObject` com **retentativas**, porque em acesso remoto a área de transferência costuma estar ocupada. Mostra "Copiado!".
- **Ajuda (F1)** mostra o manual do N1 ([`docs/MANUAL.txt`](docs/MANUAL.txt)), embutido no .exe.
- Logo e ícone embutidos (ícone com 7 tamanhos, de 16 a 256).

### 8. Pasta de relatórios

Grava em `DiagBIG_relatorios\` (ao lado do .exe ou na Área de Trabalho) e mantém os **10 mais recentes por PC**, para permitir comparar antes e depois sem acumular arquivos. Só apaga arquivos com o próprio padrão de nome `DiagBIG_<PC>_<aaaaMMdd_HHmmss>.txt`; qualquer outro arquivo na pasta é ignorado.

---

## Garantias de projeto

| Garantia | Como |
|---|---|
| Somente leitura | Só `EventLogReader`, leitura de registro, WMI de consulta e leitura de arquivos compartilhada. A única escrita é o próprio TXT e a limpeza dos TXT antigos do DiagBIG |
| Não trava o banco | `.err` aberto com `FileShare.ReadWrite \| Delete`, só o final |
| Falha isolada | Cada parte em `try/catch` próprio; o erro vira `NÃO VERIFICADO: motivo` naquela seção |
| Sem falso OK | `OK` só quando todos os blocos daquela linha foram verificados e nada foi achado |
| Leve | Filtros de nível e período no XPath, sem busca recursiva no disco, teto de 20.000 eventos por consulta |
| Um arquivo só | Sem instalador, sem DLL, sem `.config`, sem internet |

## Decisões técnicas

| Decisão | Motivo |
|---|---|
| **C# WinForms, .NET Framework 4.0 (`net40`)** | Roda em qualquer 4.x, do Windows 7 SP1 ao 11, sem instalar nada no Windows 10/11 |
| **Projeto SDK-style + `Microsoft.NETFramework.ReferenceAssemblies`** | Compila no Ubuntu com `dotnet build` |
| **Interface em código, sem `.resx`** | Evita os problemas de geração de recursos fora do Windows |
| **Recursos embutidos via `EmbeddedResource`** (logo, manual) | Continua um único `.exe` |
| **Manifesto `requireAdministrator`** + `supportedOS` do Win7 ao Win11 | Log de eventos/SMART exigem admin; versão do Windows correta |
| **AnyCPU sem Prefer32Bit** | Roda 64 bits em Windows 64 bits (registro e WMI sem redirecionamento) |
| **Lógica separada em `Core/`**, sem dependência do Windows | Testável no Linux; `WinPath` próprio porque `System.IO.Path` no Linux usa `/` |

## Estrutura

```text
src/DiagBIG/
  Core/        lógica pura (testada): Config, ImagePathParser, MyIniParser, DbPathResolver,
               ErrTailReader, ErrLogAnalyzer, PowerEvents, Storage, Grouping, ReportBuilder, WinPath, ActionPlan, MaintenancePort, MyIniEditor, WmiRepo
  Windows/     Collector (orquestra), EventLogs, DbDiscovery, SystemInfo (SMART, boot, unidades)
  UI/          MainForm, HelpForm, MaintenanceForm, ConfirmTypeForm, WmiRepairForm, ChkdskForm
  Resources/   diagbig.ico
  app.manifest
tests/DiagBIG.Tests/   xUnit em net8.0 compilando os mesmos arquivos de Core/
amostras/              .err falsos (MySQL 4, MySQL 5.1, MariaDB 10.4, MySQL 8) e my.ini de exemplo
docs/MANUAL.txt        manual do N1 (botão Ajuda)
TESTE-NA-VM.txt        roteiro de teste manual no Windows
simulador/             SIMULAR.bat + simular.ps1: cria cada cenário (disco, banco, energia, relógio, WMI, porta) na VM
ESPECIFICACAO_DiagBIG.md   pedido inicial + o que foi construído depois
```

## Testes

- **258 testes** xUnit (`dotnet test`) sobre a lógica de `Core/`: ImagePath (inclusive executáveis do MySQL 4 e `mysqld` sem `.exe` do 5.1), my.ini (WinMySQLadmin do MySQL 4, instalador do 5.1, ordem de leitura), regras do `.err` (inclusive `mysql.err`), datas nos três formatos (inclusive UTC → local), herança de data, contexto de crash, período, agrupamento, resumo de três estados, montagem do TXT, limite do resumo, leitura do final do arquivo com ele aberto por outro processo, UTF-8/Windows-1252, eventos de energia, regra de eventos de disco e detecção de RAID (incluindo os falsos positivos de VM e de Intel RST), retenção de relatórios e o manual citando todos os itens do RESUMO.
- As **amostras** em `amostras/` são usadas diretamente pelos testes.
- O que depende do Windows (EventLog, WMI, registro, janela) é testado à mão com o roteiro [`TESTE-NA-VM.txt`](TESTE-NA-VM.txt): disco com `Write-EventLog`, `.err` com linhas injetadas, `.err` renomeado/ausente, reinício normal e desligamento forçado da VM, modo sem janela e botões.

## Como estender

Tudo o que é ajustável está em [`src/DiagBIG/Core/Config.cs`](src/DiagBIG/Core/Config.cs): fontes de disco, IDs, executáveis do banco, pastas da varredura, padrões do `.err`, linhas de contexto de crash, tamanho lido do `.err`, quantidade de ocorrências detalhadas, limite do resumo e retenção de relatórios.

## Limitações conhecidas

- **SMART** clássico não funciona em VM, em boa parte dos RAIDs e em alguns NVMe; nos NVMe o DiagBIG tenta os contadores de confiabilidade e só fica `NÃO VERIFICADO` se eles também não existirem (VM, RAID).
- O DiagBIG **não roda teste de memória**: ele só lê o que o Windows já registrou. Sem `mdsched`/MemTest86 feito, a RAM só é suspeita por indício.
- Com **Inicialização Rápida**, "Desligar" não aparece como desligamento no bloco LIGA/DESLIGA (é hibernação).
- O `.err` é lido só nos **últimos 10 MB**; o cabeçalho mostra até onde a leitura alcançou.
- Se o log do Windows foi sobrescrito ou limpo, o período anterior não existe mais; o relatório avisa.

## Os 8 casos do N1 (resumo)

| # | Caso | Quem aciona |
|---|---|---|
| 1 | Nada encontrado | N/A (Não se aplica) |
| 2 | Só tabelas danificadas | N2 sistema (force 1 ou 2 na porta de manutenção; após as 20:00, equipe técnica) |
| 3 | Disco com defeito: Crítico/Erro de `disk`/`Ntfs` dos últimos 60 dias (único filtro, 1.7.5/1.7.6) | equipe técnica (trocar disco/servidor) |
| 4 | Banco danificado além de tabelas, no `.err` de hoje | equipe técnica (reinstalar) |
| 5 | Reparo do Windows | N1, N2 e equipe técnica (o N1 coleta e aciona; o N2 faz DISM e SFC; equipe técnica se o N2 não resolver ou após as 20:00) |
| 6 | Só queda de energia | técnico da farmácia (no-break, fonte, tomada, bateria da placa-mãe) |
| 7a | Pouco espaço em disco | o próprio N1 |
| 7b | Data/hora errada do Windows | o próprio N1 (se voltar a errar: técnico da farmácia, bateria CR2032) |

## Passo a passo para o suporte

1. **Coletar:** o N1 abre o `DiagBIG.exe` no PC do cliente (ou o servidor do banco), aceita o UAC e espera a coleta.
2. **Ler a tela essencial:** QUEM ACIONAR e PARA O N1 dizem o que fazer. **Copiar resumo** (até 3.500 caracteres) cola no caso; **Mostrar relatório completo** e **Abrir TXT** trazem tudo.
3. **Acionar:** conforme a tabela dos 8 casos. O N2 segue o roteiro do relatório (`ActionPlan`) e usa **Ferramentas > Manutenção do banco** no caso "só tabelas".
4. **Manutenção do banco (N2):** aplicar o force pede duas confirmações (a segunda é digitar o nome do PC). Porta 3307, ou a próxima livre se o cliente já a usa. Depois **Tirar o force** e, por fim, **Restaurar** o `my.ini` original. Rodar `bigupdate`, `acertaestrutura` e `acertasequenciador`.
5. **Reparar WMI:** fora do movimento, quando o relatório avisar "ATENÇÃO WMI".
6. **Automação / suporte técnico:** `DiagBIG.exe --sem-janela [--dias 7|30|90]` gera só o TXT.

## Histórico de versões

| Versão | O que entrou |
|---|---|
| 1.3.1 | Coletor de disco, energia e MySQL/MariaDB; resumo de três estados |
| 1.4.0 | MySQL 4 e 5.1 |
| 1.5.0 – 1.5.4 | Windows Server e RAID; causas prováveis, tela azul, memória, avisos do `my.ini`, bad block, Ntfs 55, banco que não sobe |
| 1.6.0 – 1.6.2 | ONDE ESTÁ O PROBLEMA; O QUE FAZER (trocar disco x reparar); `dism.log`/`CBS.log`; botão chkdsk |
| 1.6.3 | Bloco PARA O N1 (N2 / equipe técnica); ocorrências agrupadas com horários; 6008 junto do Kernel-Power 41 |
| 1.6.4 – 1.6.8 | Testar memória (mdsched); unidade/disco nos eventos; avisos de relógio e `my.ini`; mapa do disco físico; banco recém-instalado já corrompendo |
| 1.7.0 | Tela essencial por caso; Manutenção do banco; Reparar WMI; menu Ferramentas; relatórios por procedimento |
| 1.7.1 | Botão de manutenção incluído por padrão (porta 3307 ou a próxima livre, duas confirmações); quebra de linha nas telas e relatórios |
| 1.7.2 | LIGA/DESLIGA agrupado mostra usuário, processo, tipo, motivo e comentário do User32 1074 |
| 1.7.7 | Filtro da troca com curinga: fonte `disk`/`Disk` e **qualquer `Ntfs*`** (com ou sem `Microsoft-Windows-`), no lugar da lista fixa; o limite de 60 dias vale só para esse filtro (o encaminhamento ao N2 por evento de disco segue como antes) |
| 1.7.6 | Troca do servidor/disco só com evento de **60 dias ou menos** (`Config.SwapMaxAgeDays`), qualquer que seja o período escolhido (o histórico antes do período entra se tiver até 60 dias; num período de 90, o que passa de 60 não entra); QUEM ACIONAR sem encaminhamento passa a mostrar **"N/A (Não se aplica)"** |
| 1.7.5 | **Troca do servidor/disco com um filtro só** (`Core/SwapFilter.cs`): log Sistema, fontes `disk`, `Ntfs`, `Microsoft-Windows-Ntfs`, `NtfsLog_*` e `Ntfs-UBPM`, níveis Crítico e Erro, no período; SMART, DISM/SFC, banco recém-instalado, avisos `disk 153`, outras fontes e histórico antes do período não decidem mais a troca. **Banco só de hoje** (`Core/DbToday.cs`): os casos do banco (tabelas, reinstalar, terminal saudável, causas) olham só as linhas do `.err` ativo e os eventos do banco com a data da execução; os dias anteriores ficam no relatório para consulta. Motivo: PC saudável recebia "trocar" ou "reinstalar" por sinais antigos ou indiretos |
| 1.7.4 | InnoDB 10.4 (tabela entre crases) reconhecida: "só tabelas" deixa de virar "reinstalar"; sem a linha da bateria (CR2032) quando o relógio está OK; roteiro das tabelas com OPTIMIZE, CHECK TABLE e dump/DROP/reimport; varredura do `.err` inteiro (`Core/ErrHistoryScanner.cs`: tabelas e quedas antes dos últimos 10 MB); "TERMINAL SAUDÁVEL" quando o banco subiu depois do último erro, sem force e 5 min sem erro, e, para o DISM/SFC, só uma linha OBS (o `dism.log`/`CBS.log` não provam reparo bem-sucedido) |
