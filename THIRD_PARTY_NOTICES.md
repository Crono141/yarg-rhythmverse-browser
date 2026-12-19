# Third-party notices

Code in this repository that started from another project's code is listed here, with that project's license. Each such file also names its source in a header comment. Update this file in the same commit that adds such code.

## YARG-Setlist-Bridge

<https://github.com/d4g/YARG-Setlist-Bridge>, released into the public domain under the Unlicense. No notice is required; credited anyway.

Used in:

- `src/YargRhythmverseBrowser.csproj`, `Directory.Build.props`, `local.props.example`: building against an installed YARG's assemblies through a git-ignored `local.props`, and the deploy step.
- `src/Game/YargProbe.cs`: keeping YARG-facing calls in `NoInlining` methods so a renamed YARG member fails at a catchable call site.

## Planned

These MIT projects are the planned sources for later phases. Their copyright lines go here, with the full MIT text, when code from them is first added:

- YargNetplay, <https://github.com/Johnnycyan/YargNetplay>: Copyright (c) 2026 Johnnycyan
- YARGLE, <https://github.com/djrobson5/YARGLE>: Copyright (c) 2026 djrobson5
