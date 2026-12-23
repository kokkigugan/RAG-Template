<#
.SYNOPSIS
    Self-service scaffolding script to create a new .NET Local RAG service from this template.
.EXAMPLE
    .\scripts\new-rag-service.ps1 -Name "AcmeLocalRag" -OutputDir "..\AcmeLocalRag" -VectorStore Qdrant -AiProvider Ollama
#>
param(
    [Parameter(Mandatory = $true)]
    [string]$Name,

    [string]$OutputDir = ".\generated\$Name",

    [ValidateSet("InMemory", "Qdrant", "PgVector")]
    [string]$VectorStore = "InMemory",

    [ValidateSet("Ollama", "OpenAI")]
    [string]$AiProvider = "Ollama",

    [switch]$SkipBlazorUi,
    [switch]$SkipEval
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot

Write-Host "Installing local template from $repoRoot..." -ForegroundColor Cyan
dotnet new install $repoRoot --force | Out-Null

$uiFlag = if ($SkipBlazorUi) { "false" } else { "true" }
$evalFlag = if ($SkipEval) { "false" } else { "true" }

Write-Host "Scaffolding '$Name' into '$OutputDir' (AI=$AiProvider, VectorStore=$VectorStore)..." -ForegroundColor Cyan
dotnet new rag-dotnet `
    --name $Name `
    --output $OutputDir `
    --AiProvider $AiProvider `
    --VectorStore $VectorStore `
    --IncludeBlazorUi $uiFlag `
    --IncludeEval $evalFlag

Write-Host "Done! Next steps:" -ForegroundColor Green
Write-Host "  cd $OutputDir"
Write-Host "  ollama pull llama3.2; ollama pull nomic-embed-text"
Write-Host "  dotnet test"
