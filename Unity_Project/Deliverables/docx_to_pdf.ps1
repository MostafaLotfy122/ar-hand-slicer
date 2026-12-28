param([string]$docx, [string]$pdf)
$word = New-Object -ComObject Word.Application
$word.Visible = $false
try {
  $doc = $word.Documents.Open($docx, $false, $true)
  $pages = $doc.ComputeStatistics(2)
  $doc.SaveAs([ref]$pdf, [ref]17)
  $doc.Close([ref]0)
  Write-Output "Paper.pdf written ($pages pages)"
} finally { $word.Quit() }
