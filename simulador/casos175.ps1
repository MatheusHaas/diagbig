# Testes da 1.7.5 na VM, com conferencia: a troca do servidor/disco so sai por Critico/Erro de disk/Ntfs no periodo, e os
# casos do banco olham so o .err de HOJE. Limpa os logs Sistema/Aplicativo antes de cada caso e restaura o .err.
param([string]$Diag, [string]$Pasta, [string]$Saida)
[Console]::OutputEncoding = [System.Text.Encoding]::GetEncoding(850)
$Sim = Join-Path $Pasta "simular.ps1"
if (-not $Saida) { $Saida = Join-Path $Pasta "Simulador_casos175-resultado.txt" }
$linhas = New-Object System.Collections.ArrayList
function Say($t, $cor = $null) { [void]$linhas.Add($t); if ($cor) { Write-Host $t -ForegroundColor $cor } else { Write-Host $t } }
function Pasta-Relatorios { foreach ($p in @((Join-Path $Pasta "..\DiagBIG_relatorios"), (Join-Path $Pasta "DiagBIG_relatorios"))) { if (Test-Path $p) { return $p } }; return $null }
function Limpar-Logs { wevtutil cl System 2>$null; wevtutil cl Application 2>$null }
function Cenario($n) { & $Sim -Cenario $n 2>&1 | ForEach-Object { Write-Host ("    " + $_) } }
function Coletar {
    $rel = Pasta-Relatorios
    if (-not $rel) { $rel = Join-Path $Pasta "..\DiagBIG_relatorios"; New-Item -ItemType Directory -Force $rel | Out-Null }
    Get-ChildItem $rel -Filter *.essencial -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    $antes = (Get-Date).AddSeconds(-1)
    Start-Process -FilePath $Diag -ArgumentList "--sem-janela", "--dias", "7" -Wait -WindowStyle Hidden
    $rel = Pasta-Relatorios
    $txt = Get-ChildItem $rel -Filter "DiagBIG_*.txt" | Where-Object { $_.LastWriteTime -ge $antes } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $ess = Get-ChildItem $rel -Filter *.essencial -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    return @{ Txt = $(if ($txt) { Get-Content -Encoding UTF8 -Raw $txt.FullName } else { "" }); Ess = $(if ($ess) { Get-Content -Encoding UTF8 -Raw $ess.FullName } else { "" }) }
}
# Junta espacos/quebras: o relatorio quebra linha em ~80 colunas.
function Bloco-N1($t) { $i = $t.IndexOf("PARA O N1"); $j = $t.IndexOf("IDENTIFICA"); if ($i -ge 0 -and $j -gt $i) { return ($t.Substring($i, $j - $i) -replace "\s+", " ") } else { return "" } }
function Quem($t) { if ($t -match "QUEM ACIONAR\r?\n-+\r?\n\s+(.+)") { return $Matches[1].Trim() } else { return "(sem QUEM ACIONAR)" } }
$res = @()
function Confere($caso, $cond, $detalhe) {
    $ok = [bool]$cond
    $script:res += [pscustomobject]@{ Caso = $caso; Resultado = $(if ($ok) { "OK" } else { "DIVERGENTE" }); Detalhe = $detalhe }
    Say ("  [{0}] {1}: {2}" -f $(if ($ok) { "OK" } else { "DIVERGENTE" }), $caso, $detalhe) $(if ($ok) { "Green" } else { "Red" })
}
function Caso($nome, $setup, $restaura) {
    Say ""; Say ("######## " + $nome + " ########") Cyan
    Limpar-Logs
    foreach ($n in $setup) { Say ("  cenario " + $n); Cenario $n }
    Start-Sleep -Seconds 3
    Say "  coletando (1 a 2 minutos)..."
    $c = Coletar
    $t = $c.Txt
    $n1 = Bloco-N1 $t
    $q = Quem $c.Ess
    Say ("  QUEM ACIONAR: " + $q)
    Say ("  PARA O N1: " + $n1)
    foreach ($n in $restaura) { Say ("  restaurando: cenario " + $n); Cenario $n }
    return @{ Txt = $t; N1 = $n1; Quem = $q }
}

Say ("######## 1.7.5: DiagBIG " + (Get-Item $Diag).VersionInfo.FileVersion + " ########") Cyan

$a = Caso "A: PC SAUDAVEL" @() @()
Confere "A saudavel" ((-not ($a.N1 -match "TROCAR|REINSTALAR")) -and $a.Quem -match "N/A \(N.o se aplica\)") ("quem: " + $a.Quem)

$b = Caso "B: SINAIS INDIRETOS (60x disk 153, disk 51, volmgr, DISM errado)" @(39, 15) @()
Confere "B indiretos nao trocam" ((-not ($b.N1 -match "TROCAR O SERVIDOR")) -and -not ($b.Quem -match "EQUIPE T")) ("quem: " + $b.Quem)

$cc = Caso "C: BAD BLOCK (disk 7, Erro)" @(1) @()
Confere "C disk 7 troca" (($cc.N1 -match "TROCAR O SERVIDOR/DISCO") -and ($cc.N1 -match "disk 7 \(1x\)") -and ($cc.Quem -match "EQUIPE T")) ("quem: " + $cc.Quem)

$d = Caso "D: NTFS 55 (Erro)" @(13) @()
Confere "D Ntfs 55 troca" (($d.N1 -match "TROCAR O SERVIDOR/DISCO") -and ($d.N1 -match "Ntfs 55") -and ($d.Quem -match "EQUIPE T")) ("quem: " + $d.Quem)

$e = Caso "E: .err com erro grave de ONTEM" @(38) @(9)
Confere "E .err de ontem nao decide" ((-not ($e.N1 -match "REINSTALAR|TROCAR|Acione o N2")) -and ($e.N1 -match "BANCO: s. as linhas do \.err ativo") -and ($e.Quem -match "N/A \(N.o se aplica\)")) ("quem: " + $e.Quem)

$f = Caso "F: .err com o mesmo erro HOJE" @(6) @(9)
Confere "F .err de hoje reinstala" (($f.N1 -match "REINSTALAR NO MESMO TERMINAL") -and ($f.Quem -match "EQUIPE T")) ("quem: " + $f.Quem)

$g = Caso "G: disk 7 + Ntfs 55 com 61 DIAS (1.7.6)" @(40) @()
Confere "G 61 dias nao troca" (-not ($g.N1 -match "TROCAR O SERVIDOR")) ("quem: " + $g.Quem)

$h = Caso "H: disk 7 + Ntfs 55 com 59 DIAS (1.7.6)" @(41) @()
Confere "H 59 dias troca" (($h.N1 -match "TROCAR O SERVIDOR/DISCO") -and ($h.N1 -match "60 dias") -and ($h.Quem -match "EQUIPE T")) ("quem: " + $h.Quem)

Say ""
Say "================ RESUMO 1.7.5 / 1.7.6 ================" Cyan
foreach ($r in $res) { Say ("  {0,-30} {1,-11} {2}" -f $r.Caso, $r.Resultado, $r.Detalhe) $(if ($r.Resultado -eq "OK") { "Green" } else { "Red" }) }
Say ("  " + ($res | Where-Object { $_.Resultado -eq "OK" }).Count + "/" + $res.Count + " OK")
Set-Content -Path $Saida -Value $linhas -Encoding UTF8
Write-Host ("Salvo em " + $Saida)
