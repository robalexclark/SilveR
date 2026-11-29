# SilveR

SilveR is a cross platform (Windows, Linux & macOS) statistical analysis system with the UI written in .net core (currently 8.0.x), hosted in an Electron shell using Electron.net, local data storage in SQLLite and the statistical analysis performed in R 4.4.1.

### Branded as InVivoStat

The SilveR project is currently branded as the pharmaceutical statistical analysis system known as InVivoStat and hosted at http://invivostat.co.uk/. However, the statistical analyses in this system are applicable to non-pharmaceutical studies. The system is designed so that the branding can be easily changed.

## Getting Started

Clone the project, open in Visual Studio, optionally run the tests, and then debug or publish. The repo contains a stripped down version of R 4.4.1 for windows so that it should produce analyses straight away (linux and mac need to install their own). You can always point the system at your own R setup (YMMV!)

### Current Build

[![Build Status](https://dev.azure.com/robalexclark/SilveR/_apis/build/status/robalexclark.SilveR?branchName=master)](https://dev.azure.com/robalexclark/SilveR/_build/latest?definitionId=9&branchName=master)

### Installing

SilveR is a self-hosted web app written in .net core, running in an Electron shell, designed to run locally on Windows, Linux and macOS.

The Windows installer, Linux AppImage, and macOS DMG include WebR with the pinned R packages. Installed desktop builds run analyses offline without a separate R or Node installation.

For a source checkout, follow the [WebR staging instructions](docs/webr-packaging.md#summary-statistics-proof-of-concept). If you use native R for development, set `AppSettings:CustomRScriptLocation` to your Rscript executable and install the packages listed in `SilveR/setup/RPackagesInstall.R`.

#### Running Locally

To run the published system locally in a browser run SilveR.exe. A console window will appear stating that the system is listening on http://localhost:5000. Open your browser and navigate to that location.

To run through an analysis:
1) Click on the Data tab and import your csv or xlsx file (selecting a worksheet if necessary)
2) Click on the Statistics tab select an analysis
3) Pick a dataset to analyse
4) Select some column(s) from the data to produce results for and click Submit
5) The dataset and selected columns will be passed to the configured R engine and results produced

You can open the Analysis tab to see your previous results, reanalyse to see the settings selected and re-submit your analysis.

#### Running in Electron shell
For details on how to build with the electron.net wrapper see https://github.com/ElectronNET/Electron.NET

### Running with Docker

SilveR can also be hosted in Docker (under the InVivoStat branding) to avoid installing the .NET, R and Electron dependencies locally. You can either pull the published image or build the container from this repository.

#### **Prerequisites**

**Docker** must be installed on your system. You can download it from [Docker's official website](https://www.docker.com/get-started).

#### **Option 1 – Pull the InVivoStat Image**

Pull the latest Docker image from Docker Hub:

```
docker pull invivostat/invivostat:latest
```

Then start the container (or use the Docker Desktop UI):

```
docker run -d -p 5000:5000 --name invivostat-container invivostat/invivostat:latest
```

The container listens on port 5000 internally, so you only need to choose an available host port (5000 in the example above). Browse to `http://localhost:5000/` to use the application.

#### **Option 2 – Build the Image Locally**

If you want to build from the current source (for example after making local changes), run the following commands from the repository root:

```
docker build -t invivostat/invivostat:latest SilveR
docker run -d -p 5000:5000 --name invivostat invivostat/invivostat:latest
```

The Dockerfile now exports `ASPNETCORE_URLS=http://0.0.0.0:5000`, so the app is reachable from the host without extra configuration.

The production Docker image is defined in `SilveR/Dockerfile`. The repository root `Dockerfile` is intended for the full test image used to run `dotnet test` in a container.

When you are finished, stop the container with:

```
docker stop invivostat-container    # or invivostat
```


### Architecture

Each analysis type consists of a UI defined in a View (e.g. SummaryStatistics.cshtml), a Model (e.g. SummaryStatistics.cs) and a class containing validation (e.g. SummaryStatisticsValidator.cs).

When an analysis is submitted by the user to the AnalysisController the following process occurs:

1) It is validated using any data annotations detailed in the statsmodel class and then passed through the Validate() method in the validator class.

2) If validation passes then the analysis is submitted (via a background queue) to the RProcessorService.

3) The RProcessorService exports a csv file from the selected data, and assembles a set of command line arguments from the selections made by the user with the name of the R script (e.g. SummaryStatistics.R) being passsed as the first argument.

An example of a set of command line arguments sent to R (Rscript.exe) would be as follows:

Rscript.exe SummaryStatistics.R --vanilla -args 0a76cd64-ab69-4315-84eb-809b967a6afd.csv Respivs_sp_ivs2,Resp8 None Cat4 Cat5 Cat6 Cat456 Y Y Y N N N N N Y 95 N N

The Rscript.exe process is launched via Process.Start and runs with the output from the analysis saved as an html file. This output is parsed to inline any graphics and saved (along with the R console output) to the local database.

Viewing of the results file entails the inline html being extracted from the local database and injected into a page.

## Built With

* [.net Core](https://dotnet.microsoft.com/download) - The web framework used
* [electron.net](https://github.com/ElectronNET/Electron.NET) - Hosts in local web app as a desktop applicaton
* [sqllite](https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core/) - Local data storage of data files and analyses
* [R](https://www.r-project.org/) - The R system for statistical analysis, powered by R script files

## Ongoing and Future Development 

1) Finialise setup process on linux and osx
2) Port to Blazor/razor components
3) Investigate further modules for development

## Contributing or Issues

If you would like to contribute or if you find an issue with the system then please raise an issue ticket. I'm happy to help developers write modules for the main branch of the system as long as the statistical methodology is reasonably mainstream. 

## License

This project is licensed under the [MIT License](https://opensource.org/licenses/MIT)

## Test Failure Summary

After running tests (for example via `dotnet test`), you can generate a concise text summary of any failed tests by running:

```
pwsh build/summarize-trx.ps1 -SearchRoot . -OutPath test-failures-summary.txt
```

The Azure Pipeline is configured to emit `.trx` results and executes this script automatically, publishing `test-failures-summary.txt` with the build artifacts.
