# Third-party components

GroupWorkbench builds AtomUI from the source checkout under `third_party/AtomUI`. No upstream source modifications are required by this application.

| Component | Version / source | License |
| --- | --- | --- |
| AtomUI | 6.3.2 source, commit `26058128edbaf83deb0116e916d0978ed78512ee`, https://github.com/AtomUI/AtomUI | LGPL-3.0; see upstream LICENSE |
| Avalonia | 12.2.1, https://github.com/AvaloniaUI/Avalonia | MIT |
| Iciclecreek.Avalonia.Terminal | 4.2.1, https://github.com/tomlm/Iciclecreek.Avalonia.Terminal | MIT |
| Terminal reference checkout | `18304fe6b1fe286e632fafd78d1fb84367e3d07f` | MIT |
| Porta.Pty | 2.2.4, https://github.com/tomlm/Porta.Pty | See NuGet package license |
| XTerm.NET | 3.0.3 | See NuGet package license |
| Microsoft.Data.Sqlite | 10.0.0 | MIT |
| CommunityToolkit.Mvvm | 8.4.0 | MIT |
| Serilog.Sinks.File | 7.0.0 | Apache-2.0 |

Other transitive packages retain their own licenses and notices. The authoritative dependency list is the restored NuGet project assets file. AtomUI is dynamically linked as separate assemblies; do not remove its copyright/license notices. Redistribution should include its matching source or a compliant source offer, the source/build instructions, and a way to relink a modified AtomUI. This workspace includes the matching source checkout. See `scripts/publish.ps1` for packaging; this development preview is not a signed installer.

The terminal checkout under `third_party/TerminalReference` is reference source, not a second product build. The app links the pinned NuGet package.
