[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$BaselineAssembly,
    [Parameter(Mandatory=$true)][string]$CandidateAssembly,
    [Parameter(Mandatory=$true)][string]$DependencyDirectory
)
$ErrorActionPreference = 'Stop'
# Run under PowerShell 7 with a compatible .NET runtime. The resolver is
# compiled so it is safe when the audio worker requests an assembly.
Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
public sealed class AudioMeterRegressionContext : AssemblyLoadContext {
    private readonly string directory;
    public AudioMeterRegressionContext(string directory)
        : base("AudioMeterRegression-" + Guid.NewGuid().ToString("N"), false) {
        this.directory = directory;
    }
    protected override Assembly Load(AssemblyName name) {
        string path = Path.Combine(directory, name.Name + ".dll");
        return File.Exists(path) ? LoadFromAssemblyPath(path) : null;
    }
}
'@

function Test-Assembly([string]$Path, [bool]$Patched) {
    $context = [AudioMeterRegressionContext]::new(
        (Resolve-Path -LiteralPath $DependencyDirectory).Path)
    $assembly = $context.LoadFromAssemblyPath((Resolve-Path -LiteralPath $Path).Path)
    $proxy = $assembly.GetType('AuroraRgb.Modules.AudioCapture.AudioDeviceProxy', $true)
    $flags = [Reflection.BindingFlags]'Public,NonPublic,Instance'
    $nestedFlags = [Reflection.BindingFlags]'Public,NonPublic'
    $closures = @($proxy.GetNestedTypes($nestedFlags) |
        Where-Object { $_.GetMethod('<get_MasterPeakValue>b__0', $flags) })
    if ($closures.Count -ne 1) { throw 'Expected exactly one audio-meter callback.' }
    $closure = $closures[0]
    $method = $closure.GetMethod('<get_MasterPeakValue>b__0', $flags)
    $completionField = $closure.GetField('tcs', $flags)
    $ownerField = $closure.GetField('<>4__this', $flags)

    # Force an exception inside the actual compiled callback, without needing
    # any physical audio endpoint. The baseline must leave the waiter incomplete.
    $instance = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($closure)
    $completion = [System.Threading.Tasks.TaskCompletionSource[float]]::new()
    $completionField.SetValue($instance, $completion)
    $exceptionType = 'No exception'
    try { $method.Invoke($instance, @()) } catch {
        $inner = $_.Exception
        while ($inner.InnerException) { $inner = $inner.InnerException }
        $exceptionType = $inner.GetType().FullName
    }
    if ($exceptionType -ne 'System.NullReferenceException') {
        throw "Unexpected exception: $exceptionType"
    }
    if (!$Patched) {
        if ($completion.Task.IsCompleted) { throw 'Baseline did not reproduce missing completion.' }
        Write-Host 'PASS: baseline callback throws and leaves completion pending.'
        return
    }
    if (!$completion.Task.IsCompletedSuccessfully -or $completion.Task.Result -ne 0) {
        throw 'Patched callback must complete with silence before propagating the exception.'
    }
    Write-Host 'PASS: patched callback completes with zero and still propagates the exception.'

    # A regular no-device read is also valid and must complete normally.
    $owner = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($proxy)
    $next = [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($closure)
    $nextCompletion = [System.Threading.Tasks.TaskCompletionSource[float]]::new()
    $completionField.SetValue($next, $nextCompletion)
    $ownerField.SetValue($next, $owner)
    $method.Invoke($next, @())
    if (!$nextCompletion.Task.IsCompletedSuccessfully -or $nextCompletion.Task.Result -ne 0) {
        throw 'No-device read should complete normally with zero.'
    }
    Write-Host 'PASS: subsequent no-device callback completes normally.'
}
Test-Assembly $BaselineAssembly $false
Test-Assembly $CandidateAssembly $true
