; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PTL003 | PatTech.Localization | Warning | WordsKeyAnalyzer: a reference, constant or selector in a words.ini value must name a declared words key, and not its own
PTL004 | PatTech.Localization | Disabled | WordsKeyAnalyzer: a key a words.ini declares keeps the naming conventions
