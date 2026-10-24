# Compiles helper/Ampel.cs the same way the extension does at runtime: with Windows PowerShell 5.1 and
# the C# compiler of the .NET Framework that is part of Windows. Used by CI; also handy locally:
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check-helper.ps1
# Keep the assembly list in sync with `references` in extension.js.
$ErrorActionPreference = 'Stop'
$source = Join-Path $PSScriptRoot '..\helper\Ampel.cs'

$bytes = [IO.File]::ReadAllBytes($source)
$nonAscii = @($bytes | Where-Object { $_ -gt 127 }).Count
if ($nonAscii) { throw "helper/Ampel.cs must be ASCII-only (Windows PowerShell reads it with the ANSI code page), found $nonAscii non-ASCII bytes" }

$n = 'System.Windows.Forms', 'System.Drawing', 'System.Web.Extensions', 'UIAutomationClient', 'UIAutomationTypes',
     'PresentationFramework', 'PresentationCore', 'WindowsBase', 'WindowsFormsIntegration', 'System.Xaml', 'System.Management.Automation'
Add-Type -AssemblyName $n
$r = @([AppDomain]::CurrentDomain.GetAssemblies() | Where-Object { $n -contains $_.GetName().Name -or $_.GetName().Name -eq 'System.Core' } |
       ForEach-Object { $_.Location } | Select-Object -Unique)
Add-Type -Path $source -ReferencedAssemblies $r
"compiled $([AmpelForClaudeCode.Program].FullName) with PowerShell $($PSVersionTable.PSVersion) on .NET $([Environment]::Version)"
