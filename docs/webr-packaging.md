# Packaging R with WebR on macOS and Linux

WebR can remove the separate R installation. The Linux smoke test ran SilveR's existing R availability script with R 4.6.0 from WebR 0.6.1. Full analysis compatibility is the release gate. The strongest fit is a local Node worker launched by the existing .NET service. [WebR installation](https://docs.r-wasm.org/webr/latest/downloading.html) · [WebR 0.6.1 release](https://github.com/r-wasm/webr/releases/tag/v0.6.1)

## How it would fit

- Ship a pinned Node executable for each supported OS and architecture, the WebR npm distribution and a prebuilt Wasm package library. Node loads WebR binaries from the local module directory by default. The npm registry reported about 49 MB unpacked for WebR 0.6.1 alone, before Node or additional R packages. [WebR installation](https://docs.r-wasm.org/webr/latest/downloading.html) · [npm release](https://www.npmjs.com/package/webr/v/0.6.1)
- Launch one worker per analysis from [RProcessorService](../SilveR/Services/RProcessorService.cs). Mount its job directory using WebR's Node-only `NODEFS`, set the R working directory, translate the existing argument vector and source the existing R script. Keep .NET's output processing, database writes and process timeout. Wire the same engine into the availability check in [HomeController](../SilveR/Controllers/HomeController.cs). This approach can work with Electron and headless .NET. [WebR filesystem mounts](https://docs.r-wasm.org/webr/latest/mounting.html)
- Build or stage the R library in CI and publish it with the installer. The shipped worker can mount the library and add it to `.libPaths()` at startup. Pin the full package set with the WebR version and keep hashes. The Emscripten upgrade in WebR 0.6 made binaries from older versions incompatible. [WebR package libraries](https://docs.r-wasm.org/webr/latest/packages.html) · [Cross-compiling packages](https://docs.r-wasm.org/webr/latest/building.html) · [WebR 0.6.0 release](https://github.com/r-wasm/webr/releases/tag/v0.6.0)

## Evidence

- On Linux, WebR 0.6.1 under Node 24.19.0 read a host CSV using the existing `commandArgs(TRUE)[3]` convention. The worker wrote host HTML and produced PNG, JPEG, TIFF, SVG and PDF files. The existing `RRunner.R` ran unchanged with R2HTML 2.3.4 and produced the expected heading in its host HTML. Cairo can use WebR's bundled fonts, so plot layout and character coverage still need comparison. [WebR plotting and fonts](https://docs.r-wasm.org/webr/latest/plotting.html)
- A second fresh process loaded the staged R2HTML without an install call, with `PATH=/nonexistent` and Node invoked by absolute path. The network interface was available. Staging the library directly into the host mount emitted extraction and I/O warnings, although both processes loaded the package. Verify a clean build-time staging procedure and repeat the test with network access disabled.
- The live R 4.6 Wasm indexes listed all directly identified packages from [the setup script](../SilveR/setup/RPackagesInstall.R) and [analysis scripts](../SilveR/Scripts), accounting for bundled `grid` and sourcing `mixOmics` from Bioconductor's R-universe. The indexes also list `mmrm`, `hassediagrams`, and the high-interest `mixOmics` dependencies `rgl`, `rARPACK` and `BiocParallel`. Index coverage establishes availability for staging. Successful dependency resolution, package loading and statistical execution remain to be measured. [WebR R 4.6 index](https://repo.r-wasm.org/bin/emscripten/contrib/4.6/PACKAGES.gz) · [Bioconductor R 4.6 index](https://bioc.r-universe.dev/bin/emscripten/contrib/4.6/PACKAGES.gz)

- A separate `mmrm` install-and-load probe timed out after 45 seconds without diagnostic output. The package index lists a binary, but runtime compatibility remains unverified.
- The current Wasm build of `hassediagrams` 3.0 loaded with its dependencies, but its function signature starts with `design`. The script calls it with `datadesign` and the bundled Windows library uses 2.1. A smoke test also loaded the pure-R 2.1 package from the bundled Windows library with the Wasm dependencies and found the expected `datadesign` argument. Build the release package from pinned 2.1 source and run the existing Hasse diagram fixtures. [HasseDiagramGenerator.R](../SilveR/Scripts/HasseDiagramGenerator.R#L94)

## Release gates

1. Stage a locked library and load every directly used package in a fresh worker. Start with `mixOmics`, `mmrm` and `hassediagrams`, then run the associated analyses.
2. Run the integration suite against the existing native R baseline and compare statistics, warnings, HTML, plots and exports. Record intentional version-related differences and check performance and peak memory on large jobs.
3. Smoke-test packaged Electron and headless builds without system R, system Node or network access on each supported macOS and Linux architecture. Verify exit codes and timeout cleanup, macOS signing, installer size and redistribution notices for the pinned stack.

Keep native R available while evaluating the worker. Native R bundled per platform is also a viable route if WebR fails the package or numerical parity checks, and would reuse the existing Rscript contract.

## Summary Statistics proof of concept

Stage the bundle on the machine that will run SilveR. Staging needs network access, Python 3.12 or later, Node with npm, curl, and Podman or Docker. SilveR uses the staged bundle at runtime without these tools or a network connection. Run from the repository root.

```sh
python3 build/webr-poc/stage.py
```

The command prints the bundle's absolute path. Set `AppSettings__WebRBundlePath` to that path when starting SilveR. For example, on Linux x64:

```sh
export AppSettings__WebRBundlePath="$PWD/SilveR/bin/webr-poc/linux-x64"
dotnet run --project SilveR/SilveR.csproj
```

Setting the bundle path routes all 30 registered modules through WebR. Its analysis log identifies the WebR engine. For a source checkout without a published WebR bundle, unset the environment variable to use native R again. The staging script selects the host architecture. It targets Linux x64, Windows x64 and ARM64, and macOS ARM64 and x64. On Windows, use Docker or Podman in Linux-container mode for the WebAssembly compiler. The Windows bundle uses `node.exe` with the same pinned WebR and R package inputs.

For Windows x64 in PowerShell:

```powershell
python build/webr-poc/stage.py
$env:AppSettings__WebRBundlePath = (Resolve-Path SilveR/bin/webr-poc/win-x64).Path
dotnet run --project SilveR/SilveR.csproj
```

Use `win-arm64` on Windows ARM64. The desktop pipeline packages the x64 Windows, Linux and macOS builds. Windows and macOS need native installation and integration testing.

The Windows staging step adapts the pinned WebR JavaScript loader to Node’s Windows file URL rules. In a Windows x64 Node run under Wine, WebR reported R 4.6.0, loaded every required R package, and produced HTML and a PNG from a CSV in a job directory containing spaces.

Run the integration suite with the bundle configured:

```sh
dotnet test SilveR.IntegrationTests/SilveR.IntegrationTests.csproj
```

To repeat the offline run, build the integration tests first and make the .NET 10 SDK image available locally. On Linux x64 with Podman:

```sh
podman run --rm --network=none --security-opt label=disable \
    -v "$PWD:$PWD" -w "$PWD" \
    -e AppSettings__WebRBundlePath="$PWD/SilveR/bin/webr-poc/linux-x64" \
    -e DOTNET_USE_POLLING_FILE_WATCHER=1 \
    mcr.microsoft.com/dotnet/sdk:10.0 sh -ec '
        ! command -v Rscript
        ! command -v node
        dotnet vstest SilveR.IntegrationTests/bin/Debug/net10.0/SilveR.IntegrationTests.dll \
            /Logger:trx
    '
```

### Linux x64 results

The original Summary Statistics bundle occupied 374 MiB on disk. The network-disabled test run passed all 30 checks, including all 28 original Summary Statistics fixtures, the grouped plot and ZIP export, and two failure cases. The original HTML snapshots were unchanged. A separate worker test also verified that an actual R error after writing HTML produced a diagnostic and a nonzero exit.

| Fixture | Native R | WebR, offline |
| --- | ---: | ---: |
| SS21, ungrouped | 1.12 s | 3.39 s |
| SS26, grouped | 2.32 s | 6.31 s |

Each timing is one analysis log measurement. A new Node worker starts for every WebR analysis.

One Sample T-Test also passed all 17 integration tests in the network-disabled Linux container. It uses the same pinned package library.

Comparison of Means Power Analysis (dataset inputs) passed all 28 integration tests offline on Linux x64. The analysis log for PSS16 confirmed it ran through WebR.

Graphical Analysis passed all 245 integration tests offline on Linux x64.

Area Under the Curve passed all 54 integration tests offline on Linux x64. The worker handles the legacy no-argument `quit()` as a normal end to the analysis, preserving warning reports such as AUC17. R errors still fail the job.


### Full bundle

The full bundle uses pinned Wasm packages and loads every required namespace during staging. It uses mmrm 0.3.19 from R-universe, the pinned pure-R hassediagrams 2.1 package in `build/webr-poc/vendor`, and two packages built from pinned source archives with the WebR compiler image:

- Exact 3.3 includes the unchanged `uniroot.all()` function from rootSolve 1.8.2.4. This is the only rootSolve function Exact uses. The published rootSolve Wasm binary failed to load.
- cubature 1.4-1 supplies `hcubature()` for PowerTOST. It avoids the newer Cuba library whose Wasm build requires an unavailable jump symbol.

The staged full bundle occupied 577 MiB on Linux x64. Setting the bundle path opts into the experimental engine. Use native R for any analysis where the report differs from its verified baseline.


### Integration results across all modules

The offline Linux x64 suite ran without system R or Node. These counts use the full integration run and replace earlier outcomes with the targeted reruns after the package and covariance fixes. No tests were skipped. Paired and unpaired t-tests are counted on separate rows.

| Module | Passed | Failed |
|---|---:|---:|
| Area Under the Curve | 54 | 0 |
| Chi-squared and Fisher’s exact test | 28 | 0 |
| Comparison of Means Power Analysis, dataset inputs | 28 | 0 |
| Comparison of Means Power Analysis, user inputs | 27 | 0 |
| Correlation Analysis | 50 | 0 |
| Dose-response and nonlinear regression | 160 | 0 |
| Equivalence of Means Power Analysis, dataset inputs | 24 | 0 |
| Equivalence of Means Power Analysis, user inputs | 24 | 0 |
| Equivalence TOST Test | 69 | 0 |
| Graphical Analysis | 245 | 0 |
| Hasse Diagram Generator | 22 | 0 |
| Incomplete Factorial Parametric Analysis | 2 | 0 |
| Linear Regression Analysis | 58 | 0 |
| Logistic Regression Analysis | 75 | 0 |
| Multivariate Analysis | 24 | 0 |
| Nested Design Analysis | 1 | 0 |
| Nonparametric Analysis | 110 | 6 |
| One Sample T-Test | 17 | 0 |
| One-way ANOVA Power Analysis, dataset inputs | 22 | 0 |
| One-way ANOVA Power Analysis, user inputs | 18 | 0 |
| P-value Adjustment, dataset inputs | 3 | 0 |
| P-value Adjustment, user inputs | 19 | 0 |
| Paired t-Test Analysis | 82 | 0 |
| R-Runner | 1 | 0 |
| Repeated Measures Parametric Analysis | 107 | 0 |
| Single Measures Parametric Analysis | 91 | 0 |
| Single Measures to Repeated Measures Data Transformation | 49 | 0 |
| Summary Statistics | 30 | 0 |
| Survival Analysis | 16 | 0 |
| Unpaired t-Test Analysis | 21 | 0 |
| **Total** | **1477** | **6** |

The six remaining failures are Nonparametric Analysis snapshots `NP39`, `NP40`, `NP41`, `NP46`, `NP48`, and `NP107`. A focused native Linux R run reproduced the same expected-versus-actual mismatches for all six. Their snapshots were retained.

The `RMA82` snapshot was refreshed from native R after mapping the legacy `CompoundSymmetric` value to `Compound Symmetric`. Previously the report ended after the observed-data plot. The refreshed report contains the fitted model and statistical results. Native R and WebR both passed the refreshed fixture.


### Azure DevOps desktop builds

The `WebRLibrary` job builds and archives the pinned WebAssembly R library once on Linux. The Windows, Linux and macOS jobs download that artifact, add their platform’s Node executable, and check the required R packages before packaging. The Windows job also includes the shared library in the test-only ZIP.

Each platform builds and uploads its installer, then runs the solution tests against the WebR bundle inside that platform’s unpacked desktop build. Azure publishes separate test runs and diagnostics artifacts for Windows, Linux and macOS. The diagnostics contain TRX results, analysis logs and a failure summary. The test runner identifies tests that hang, and the analysis polling helper stops after 11 minutes.

The publish step places WebR beside the SilveR executable under `WebR/`. The app discovers that directory at startup. Desktop users can run analyses offline without installing R or Node. `AppSettings__WebRBundlePath` can point to a different staged bundle.

The WebR branch triggers Azure builds and publishes build artifacts. GitHub release asset updates are restricted to builds from `master`.
