<#
.SYNOPSIS
    Uploads all sample knowledge-base files to a running Rag.Api instance.
.EXAMPLE
    .\scripts\seed-sample-docs.ps1 -ApiUrl http://localhost:5080 -TenantId default
#>
param(
    [string]$ApiUrl = "http://localhost:5080",
    [string]$TenantId = "default",
    [string]$DocsPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "samples\knowledge-base")
)

$ErrorActionPreference = "Stop"
$endpoint = "$($ApiUrl.TrimEnd('/'))/api/documents/text"

if (-not (Test-Path $DocsPath)) {
    throw "Sample docs folder not found: $DocsPath"
}

$files = Get-ChildItem -Path $DocsPath -File
Write-Host "Seeding $($files.Count) document(s) from $DocsPath into $endpoint (tenant=$TenantId)..." -ForegroundColor Cyan

foreach ($file in $files) {
    $content = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8)
    $payload = @{
        title           = [System.IO.Path]::GetFileNameWithoutExtension($file.Name)
        source          = $file.Name
        content         = $content
        contentType     = if ($file.Extension -eq ".md") { "text/markdown" } else { "text/plain" }
        tenantId        = $TenantId
        skipIfUnchanged = $true
    } | ConvertTo-Json -Depth 2

    $bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
    $res = Invoke-RestMethod -Method Post -Uri $endpoint -ContentType "application/json; charset=utf-8" -Body $bytes
    $status = if ($res.skippedAsDuplicate) { "skipped (unchanged)" } else { "indexed ($($res.document.chunkCount) chunks)" }
    Write-Host "  - $($file.Name): $status" -ForegroundColor Green
}

Write-Host "Done! Try running: dotnet run --project tools/Rag.Eval -- --api $ApiUrl --retrieval-only" -ForegroundColor Cyan
