; Unshipped analyzer release
; https://github.com/dotnet/roslyn/blob/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
CAIRN001 | Cairn | Error | ApplyGenerator: an event has no Apply on the state
CAIRN002 | Cairn | Error | ApplyGenerator: two Apply methods on the state fit an event equally well
CAIRN003 | Cairn | Error | ApplyGenerator: an Apply method on the state has the wrong shape
CAIRN004 | Cairn | Error | ApplyGenerator: the grain isn't partial
CAIRN005 | Cairn | Error | ApplyGenerator: Cairn can't write the grain's Apply
CAIRN006 | Cairn | Warning | ApplyGenerator: an Apply method on the state fits no event
CAIRN007 | Cairn | Error | RaiseAnalyzer: a journal aggregate raises events past Execute
