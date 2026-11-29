using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SilveR.Helpers;
using SilveR.Models;
using SilveR.StatsModels;
using System;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace SilveR.Services
{
    public interface IRProcessorService
    {
        Task Execute(string analysisGuid);
    }


    public class RProcessorService : IRProcessorService
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly IServiceProvider services;

        public RProcessorService(IServiceProvider services)
        {
            this.services = services;
        }

        public async Task Execute(string analysisGuid)
        {
            using (IServiceScope scope = services.CreateScope())
            {
                ISilveRRepository silveRRepository = scope.ServiceProvider.GetRequiredService<ISilveRRepository>();
                AppSettings appSettings = scope.ServiceProvider.GetRequiredService<IOptions<AppSettings>>().Value;

                //declared here as used in exception handler
                string workingDir = Path.GetTempPath();
                string theArguments = null;
                string rscriptPath = null;
                bool useWebR = false;
                DirectoryInfo webRJob = null;

                try
                {
                    Stopwatch sw = Stopwatch.StartNew();

                    //get analysis
                    Analysis analysis = await silveRRepository.GetAnalysisComplete(analysisGuid);

                    //load the analysis entity into the model so that arguments can be extracted
                    AnalysisModelBase analysisModel = AnalysisFactory.CreateAnalysisModel(analysis);
                    analysisModel.LoadArguments(analysis.Arguments);

                    useWebR = appSettings.UseWebR;
                    if (useWebR)
                    {
                        webRJob = Directory.CreateTempSubdirectory("silver-webr-");
                        workingDir = webRJob.FullName;
                    }

                    //save the useroptions to the working dir
                    UserOption userOptions = await silveRRepository.GetUserOptions();

                    File.WriteAllLines(Path.Combine(workingDir, analysisGuid + ".useroptions"), userOptions.GetOptionLines(), StrictUtf8);

                    //combine script files into analysisGuid.R
                    string scriptFileName = Path.Combine(workingDir, analysisGuid + ".R");

                    List<string> scriptLines = new List<string>();
                    scriptLines.AddRange(File.ReadAllLines(Path.Combine(Startup.ContentRootPath, "Scripts", "Common_Functions.R"), StrictUtf8));
                    scriptLines.AddRange(File.ReadAllLines(Path.Combine(Startup.ContentRootPath, "Scripts", analysis.Script.ScriptFileName + ".R"), StrictUtf8));

                    if (analysisModel.CustomRCode != null)
                    {
                        scriptLines.Add(analysisModel.CustomRCode);
                    }

                    File.WriteAllLines(scriptFileName, scriptLines, StrictUtf8);

                    //csvfilename is built from the analysis guid and is also used in R to name the output at this time
                    string csvFileName = Path.Combine(workingDir, analysisGuid + ".csv");

                    if (analysisModel is AnalysisDataModelBase analysisDataModelBase) //then has data component
                    {
                        string[] csvData = analysisDataModelBase.ExportData();
                        File.WriteAllLines(csvFileName, csvData, StrictUtf8);
                    }

                    theArguments = analysisModel.GetCommandLineArguments();
                    StringBuilder output = new StringBuilder();
                    if (useWebR)
                    {
                        string bundle = Path.GetFullPath(appSettings.WebRBundlePath);
                        rscriptPath = Path.Combine(bundle, OperatingSystem.IsWindows() ? "node.exe" : "node");
                        output.Append(await RunWebR(rscriptPath, bundle, workingDir, analysisGuid, theArguments));
                    }
                    else
                    {
                        bool useBundledWindowsR = String.IsNullOrEmpty(appSettings.CustomRScriptLocation)
                            && RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

                        //if there is a custom R install setup then use that
                        if (!String.IsNullOrEmpty(appSettings.CustomRScriptLocation))
                        {
                            rscriptPath = appSettings.CustomRScriptLocation;
                        }
                        else //setup the r process (way of calling rscript.exe is slightly different for each OS)
                        {
                            if (useBundledWindowsR)
                            {
                                rscriptPath = Path.Combine(Startup.ContentRootPath, "R", "bin", "Rscript.exe");
                            }
                            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                            {
                                rscriptPath = "Rscript";
                            }
                            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                            {
                                rscriptPath = "/usr/local/bin/Rscript";
                            }
                        }

                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = rscriptPath;
                        psi.WorkingDirectory = workingDir;

                        psi.Arguments = "--encoding=UTF-8 " + FormatPreArgument(scriptFileName) + " --vanilla --args " + FormatPreArgument(csvFileName) + " " + theArguments;

                        if (useBundledWindowsR)
                        {
                            psi.Environment.Remove("RHOME");
                            psi.Environment.Remove("R_LIBS");
                            psi.Environment["R_LIBS_USER"] = "NULL";
                            psi.Environment["R_LIBS_SITE"] = "NULL";
                            // Keep the trailing placeholder because analyses read arguments by position.
                            psi.Arguments = "--vanilla " + psi.Arguments;
                        }

                        //Configure some options for the R process
                        psi.UseShellExecute = false;
                        psi.CreateNoWindow = true;
                        psi.RedirectStandardOutput = true;
                        psi.RedirectStandardError = true;
                        psi.StandardOutputEncoding = StrictUtf8;
                        psi.StandardErrorEncoding = StrictUtf8;

                        //start rscript.exe
                        Process R = Process.Start(psi);

                        bool completedOK = R.WaitForExit(10 * 60 * 1000); //10 minutes!

                        if (completedOK)
                        {
                            //need to make sure that we have got all the output so do a readtoend here
                            output.AppendLine(R.StandardOutput.ReadToEnd());
                            output.AppendLine();

                            //output the errors from R
                            string errorsFromR = R.StandardError.ReadToEnd().Trim();

                            R.Close();
                            R.Dispose();

                            if (!String.IsNullOrEmpty(errorsFromR))
                            {
                                output.AppendLine();
                                output.Append(errorsFromR);
                                output.AppendLine();
                            }
                        }
                        else //timed out, try and kill it (but usually doesnt work)
                        {
                            output.AppendLine("WARNING! The R process timed out before the script could complete");
                            output.AppendLine();

                            //get the id so can really check if it has died
                            int processID = R.Id;

                            //try and kill it
                            R.Kill();
                            R.WaitForExit(5000); //wait 5 seconds to exit, but this usually doesnt work
                            R.Dispose();

                            if (Process.GetProcesses().Any(x => x.Id == processID)) //then R failed to exit
                            {
                                throw new TimeoutException("R timed out and failed to exit gracefully, aborting analysis without reading results or log. You may need to manually kill the Rscript process. Partial results and log may be in the temp folder.");
                            }
                        }
                    }

                    TimeSpan timeElapsed = sw.Elapsed;
                    output.AppendLine();
                    output.AppendLine("Analysis by the R Processor took " + Math.Round(timeElapsed.TotalSeconds, 2) + " seconds.");

                    analysis.RProcessOutput = output.ToString().Trim();

                    //assemble the entire path and file to the html output
                    string htmlFile = Path.Combine(workingDir, analysisGuid + ".html");

                    if (File.Exists(htmlFile)) //won't exist if there is an error!
                    {
                        DirectoryInfo dir = new DirectoryInfo(workingDir);
                        FileInfo[] outputFiles = dir.GetFiles(analysis.AnalysisGuid + "*");

                        //first go through all the results files...
                        List<string> resultsFiles = new List<string>();

                        foreach (FileInfo file in outputFiles.Where(x => x.Extension == ".html" || x.Extension == ".png")) //go through all results output
                        {
                            resultsFiles.Add(file.FullName);
                        }

                        //generate the inline html
                        string inlineHtml = InlineHtmlCreator.CreateInlineHtml(resultsFiles);
                        analysis.HtmlOutput = inlineHtml;

                        //do a save at this point so that results can be shown (processing is checking for output at this point)
                        await silveRRepository.UpdateAnalysis(analysis);

                        //now go through any csv output to be imported into datasets
                        foreach (FileInfo file in outputFiles.Where(x => x.Extension == ".csv" && !x.FullName.EndsWith(analysis.AnalysisGuid + ".csv"))) //go through any dataset output (make sure dont import original csv file!)
                        {
                            DataTable dataTable = CSVConverter.CSVDataToDataTable(file.OpenRead()); //because R will write out using , separator

                            string datasetName = file.Name.Replace(analysis.AnalysisGuid, String.Empty);
                            await SaveDatasetToDatabase(silveRRepository, datasetName, dataTable);
                        }
                    }
                    else //something not right then, throw exception
                    {
                        throw new InvalidOperationException("No html output found!" + Environment.NewLine + "RProcessOutput:" + Environment.NewLine + analysis.RProcessOutput);
                    }

#if !DEBUG
                    if (!useWebR)
                    {
                        string[] filesToClean = Directory.GetFiles(workingDir, analysis.AnalysisGuid + "*");
                        foreach (string file in filesToClean)
                            File.Delete(file);
                    }
#endif
                }
                catch (System.ComponentModel.Win32Exception ex) when (!useWebR && ex.NativeErrorCode == 2)
                {
                    Analysis analysis = await silveRRepository.GetAnalysis(analysisGuid);

                    string message = "Rscript cannot be found, so no analysis was run." + Environment.NewLine;
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    {
                        message = message + "Your R installation (specifically Rscript.exe) is missing - please reinstall this application.";
                    }
                    else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
                    {
                        message = message + "No R install could be found on this system. It is recommended that you copy and run the following shell script to install the correct version of R. Then, click the 'Install R packages' button under settings to install the correct R packages." + Environment.NewLine;
                        message = message + "apt-get install r-base -y";
                    }
                    else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
                    {
                        message = message + "No R install could be found on this system. It is recommended that you download and install the following R package (https://cran.r-project.org/bin/macosx/R-3.5.2.pkg) into your OSX system. Then, click the 'Install R packages' button under settings to install the correct R packages.";
                    }

                    analysis.RProcessOutput = message;
                    await silveRRepository.UpdateAnalysis(analysis);
                }
                catch (Exception ex)
                {
                    Analysis analysis = await silveRRepository.GetAnalysis(analysisGuid);

                    string message = "ContentRoot=" + Startup.ContentRootPath + Environment.NewLine + Environment.NewLine;
                    message = message + "AnalysisGuid=" + analysisGuid + Environment.NewLine + Environment.NewLine;
                    message = message + "TempFolder=" + workingDir + Environment.NewLine + Environment.NewLine;
                    message = message + "Arguments=" + theArguments + Environment.NewLine + Environment.NewLine;
                    message = message + "Rscript=" + rscriptPath + Environment.NewLine + Environment.NewLine;
                    message = message + "ApplicationVersion=" + (Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown") + Environment.NewLine;
                    message = message + "Runtime=" + RuntimeInformation.FrameworkDescription + Environment.NewLine;
                    message = message + "OperatingSystem=" + RuntimeInformation.OSDescription + Environment.NewLine + Environment.NewLine;
                    message = message + "AnalysisOutputFiles:" + Environment.NewLine + GetAnalysisOutputFileManifest(workingDir, analysisGuid) + Environment.NewLine;
                    message = message + "Exception:" + Environment.NewLine;

                    message = message + ex.ToString();

                    analysis.RProcessOutput = message;
                    await silveRRepository.UpdateAnalysis(analysis);
                }
                finally
                {
                    webRJob?.Delete(recursive: true);
                }
            }
        }

        private static async Task<string> RunWebR(string node, string bundle, string workingDir, string analysisGuid, string arguments)
        {
            string worker = Path.Combine(bundle, "analysis-worker.mjs");
            if (!File.Exists(node) || !File.Exists(worker) || !Directory.Exists(Path.Combine(bundle, "library")))
            {
                throw new InvalidOperationException("The WebR bundle is incomplete. Check AppSettings__WebRBundlePath.");
            }

            ProcessStartInfo startInfo = new ProcessStartInfo(node)
            {
                WorkingDirectory = bundle,
                Arguments = "analysis-worker.mjs " + arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = StrictUtf8,
                StandardErrorEncoding = StrictUtf8
            };
            // Reuse .NET's native R command-line parsing for the model's positional arguments.
            startInfo.Environment["SILVER_WEBR_JOB"] = workingDir;
            startInfo.Environment["SILVER_WEBR_ID"] = analysisGuid;

            using Process process = Process.Start(startInfo);
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromMinutes(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                throw new TimeoutException("The WebR worker exceeded the ten-minute timeout." + Environment.NewLine + await stderr);
            }

            string output = (await stdout + Environment.NewLine + await stderr).Trim();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"The WebR worker exited with code {process.ExitCode}.{Environment.NewLine}{output}");

            return "Analysis engine: WebR" + Environment.NewLine + output;
        }

        private static string GetAnalysisOutputFileManifest(string workingDir, string analysisGuid)
        {
            try
            {
                FileInfo[] files = new DirectoryInfo(workingDir)
                    .GetFiles(analysisGuid + "*")
                    .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                if (files.Length == 0)
                {
                    return "(none)";
                }

                return String.Join(
                    Environment.NewLine,
                    files.Select(file => $"- {file.Name} ({file.Length} bytes, last modified {file.LastWriteTimeUtc:O})"));
            }
            catch (Exception ex)
            {
                return $"(unable to enumerate output files: {ex.GetType().Name}: {ex.Message})";
            }
        }



        private async Task SaveDatasetToDatabase(ISilveRRepository silveRRepository, string fileName, DataTable dataTable)
        {
            //get last version no based on existing dataset names
            int lastVersionNo = await silveRRepository.GetLastVersionNumberForDataset(fileName);
            Dataset dataset = dataTable.GetDataset(fileName, lastVersionNo);

            await silveRRepository.CreateDataset(dataset);
        }

        private string FormatPreArgument(string str)
        {
            return "\"" + str + "\"";
        }
    }
}
