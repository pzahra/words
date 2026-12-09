; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 1.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PTL001 | PatTech.Localization | Warning | LocalizationAnalyzer

## Release 1.4.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PTL002 | PatTech.Localization | Warning | WordsKeyAnalyzer: string passed to a [WordsKey] target must be a declared words key.

## Release 1.6.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PTL003 | PatTech.Localization | Warning | WordsKeyAnalyzer: a reference, constant or selector in a words.ini value must name a declared words key, and not its own
PTL004 | PatTech.Localization | Disabled | WordsKeyAnalyzer: a key a words.ini declares keeps the naming conventions
