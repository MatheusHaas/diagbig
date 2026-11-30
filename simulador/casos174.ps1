# Testes da 1.7.4 na VM, sozinhos e com conferencia: (A) tabelas entre crases = so tabelas, sem linha da bateria;
# (B) .err maior que 10 MB com erro antigo no comeco = varredura acha tabelas e quedas; (C) depois do reparo =
# "TERMINAL SAUDAVEL" (espera 6 min sem erro com o banco no ar). Restaura o .err no fim de cada um.
param([string]$Diag, [string]$Pasta, [string]$Saida, [int]$EsperaMin = 6)
[Console]::OutputEncoding = [System.Text.Encoding]::GetEncoding(850)
$Sim = Join-Path $Pasta "simular.ps1"
if (-not $Saida) { $Saida = Join-Path $Pasta "Simulador_casos174-resultado.txt" }
$linhas = New-Object System.Collections.ArrayList
function Say($t, $cor = $null) { [void]$linhas.Add($t); if ($cor) { Write-Host $t -ForegroundColor $cor } else { Write-Host $t } }
function Pasta-Relatorios { foreach ($p in @((Join-Path $Pasta "..\DiagBIG_relatorios"), (Join-Path $Pasta "DiagBIG_relatorios"))) { if (Test-Path $p) { return $p } }; return $null }
function Limpar-Logs { wevtutil cl System 2>$null; wevtutil cl Application 2>$null }
function Cenario($n) { & $Sim -Cenario $n 2>&1 | ForEach-Object { Write-Host ("    " + $_) } }
function Coletar {
    $rel = Pasta-Relatorios
    Get-ChildItem $rel -Filter *.essencial -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    $antes = (Get-Date).AddSeconds(-1)
    Start-Process -FilePath $Diag -ArgumentList "--sem-janela" -Wait -WindowStyle Hidden
    $txt = Get-ChildItem $rel -Filter "DiagBIG_*.txt" | Where-Object { $_.LastWriteTime -ge $antes } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $ess = Get-ChildItem $rel -Filter *.essencial -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    return @{ Txt = $(if ($txt) { Get-Content -Encoding UTF8 -Raw $txt.FullName } else { "" }); Ess = $(if ($ess) { Get-Content -Encoding UTF8 -Raw $ess.FullName } else { "" }); Arq = $txt }
}
# O relatorio quebra linhas em ~80 colunas: junta tudo em espacos simples para as conferencias de frase nao dependerem da quebra.
function Bloco-N1($t) { $i = $t.IndexOf("PARA O N1"); $j = $t.IndexOf("IDENTIFICA"); if ($i -ge 0 -and $j -gt $i) { return ($t.Substring($i, $j - $i) -replace "\s+", " ") } else { return "" } }
function Bloco-Original($t) { $i = $t.IndexOf("PARA O N1"); $j = $t.IndexOf("IDENTIFICA"); if ($i -ge 0 -and $j -gt $i) { return $t.Substring($i, $j - $i) } else { return "" } }
$res = @()
function Confere($caso, $cond, $detalhe) {
    $ok = [bool]$cond
    $script:res += [pscustomobject]@{ Caso = $caso; Resultado = $(if ($ok) { "OK" } else { "DIVERGENTE" }); Detalhe = $detalhe }
    Say ("  [{0}] {1}: {2}" -f $(if ($ok) { "OK" } else { "DIVERGENTE" }), $caso, $detalhe) $(if ($ok) { "Green" } else { "Red" })
}

Say ("######## 1.7.4: DiagBIG " + (Get-Item $Diag).VersionInfo.FileVersion + " ########") Cyan
Limpar-Logs

Say ""; Say "######## A: tabelas entre crases (InnoDB 10.4) ########" Cyan
Cenario 36
Start-Sleep -Seconds 3
$a = Coletar
$n1 = Bloco-N1 $a.Txt
Say "  ----- PARA O N1 -----"; ((Bloco-Original $a.Txt).TrimEnd() -split "`r?`n") | ForEach-Object { Say ("  | " + $_) }
Confere "A1 so tabelas (N2 SISTEMA, nao reinstalar)" (($n1 -match "N2") -and ($n1 -notmatch "REINSTALAR NO MESMO")) "destino do N1"
Confere "A2 lista gerente.edelivery_track" ($n1 -match "gerente\.edelivery_track") "tabela no N1"
Confere "A3 lista gerente.trigger_comunc_log_exec" ($n1 -match "gerente\.trigger_comunc_log_exec") "tabela no N1"
Confere "A4 sem aviso de bateria com relogio OK" ($n1 -notmatch "CR2032") "linha da pilha"
Confere "A5 banco acabou de subir: nao diz que esta no ar sem erro" ($n1 -notmatch "banco est. no ar sem erro") "silencio curto"
Confere "A7 sem TERMINAL SAUDAVEL (banco acabou de subir; DISM automatico no log nao conta)" ($n1 -notmatch "TERMINAL SAUD.VEL") "reparo do Windows"
Confere "A6 roteiro com CHECK TABLE" ($a.Txt -match "CHECK TABLE") "passo a passo"

$aguarde = $EsperaMin
Say ""; Say ("######## C: depois do reparo: espera " + $aguarde + " min sem erro com o banco no ar ########") Cyan
for ($m = $aguarde; $m -gt 0; $m--) { Write-Host ("  faltam " + $m + " min ...") ; Start-Sleep -Seconds 60 }
$c = Coletar
$n1c = Bloco-N1 $c.Txt
Say "  ----- PARA O N1 -----"; ((Bloco-Original $c.Txt).TrimEnd() -split "`r?`n") | ForEach-Object { Say ("  | " + $_) }
Confere "C1 TERMINAL SAUDAVEL: banco no ar sem erro" (($n1c -match "TERMINAL SAUD.VEL") -and ($n1c -match "banco est. no ar sem erro desde")) "banco subiu depois do ultimo erro, sem force, $aguarde min sem erro (regra: 5 min)"
Confere "C2 nao manda reinstalar" ($n1c -notmatch "REINSTALAR NO MESMO") "N1"
Say "  restaurando o .err (cenario 9)"; Cenario 9

Say ""; Say "######## B: .err maior que 10 MB com erro antigo no comeco ########" Cyan
Limpar-Logs
Cenario 37
Start-Sleep -Seconds 3
$b = Coletar
$ini = $b.Txt.IndexOf("Varredura do resto do .err")
if ($ini -ge 0) { Say "  ----- varredura -----"; (($b.Txt.Substring($ini, [Math]::Min(1500, $b.Txt.Length - $ini))) -split "`r?`n" | Select-Object -First 14) | ForEach-Object { Say ("  | " + $_) } }
Confere "B1 varredura rodou" ($ini -ge 0) "linha 'Varredura do resto do .err'"
Confere "B2 achou plugpharma_atividades (so no comeco do arquivo)" ($b.Txt -match "gerente\.plugpharma_atividades") "tabela antiga"
Confere "B3 achou estoque_comunic (transaction id)" ($b.Txt -match "gerente\.estoque_comunic") "tabela antiga"
Confere "B4 achou queda 0xc0000005" ($b.Txt -match "0xc0000005") "queda antiga"
Say "  restaurando o .err (cenario 9)"; Cenario 9

Say ""; Say "================ RESUMO 1.7.4 ================" Cyan
foreach ($r in $res) { Say ("  {0,-58} {1}" -f $r.Caso, $r.Resultado) $(if ($r.Resultado -eq "OK") { "Green" } else { "Red" }) }
Set-Content -Path $Saida -Value $linhas -Encoding UTF8
Write-Host ("Salvo em " + $Saida)
