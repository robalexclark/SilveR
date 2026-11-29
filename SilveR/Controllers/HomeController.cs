using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using SilveR.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace SilveR.Controllers
{
    public class HomeController : Controller
    {
        private readonly AppSettings appSettings;

        public HomeController(IOptions<AppSettings> appSettings)
        {
            this.appSettings = appSettings.Value;
        }

        public IActionResult Index()
        {
            ViewBag.WebRConfigured = appSettings.UseWebR;

            //check R installed
            bool rInstalled = appSettings.UseWebR || CheckRInstalled();

            if (!rInstalled) //then error as R is not found
            {
                StringBuilder stringBuilder = new StringBuilder("R is not installed or is misconfigured." + Environment.NewLine);

                if (!String.IsNullOrEmpty(appSettings.CustomRScriptLocation) && !System.IO.File.Exists(appSettings.CustomRScriptLocation))
                {
                    stringBuilder.AppendLine("R cannot be found at the custom R location (" + appSettings.CustomRScriptLocation + ").");
                }
                else
                {
                    stringBuilder.AppendLine("Use a desktop installer with WebR or configure CustomRScriptLocation for an existing R installation.");
                }

                ViewBag.ErrorMessage = stringBuilder.ToString();
            }

            return View();
        }

        private bool CheckRInstalled()
        {
            string rscriptPath = appSettings.NativeRScriptPath;

            ProcessStartInfo processStartInfo = new ProcessStartInfo(rscriptPath);
            processStartInfo.WorkingDirectory = Path.GetDirectoryName(rscriptPath);
            processStartInfo.RedirectStandardOutput = true;
            //processStartInfo.RedirectStandardError = true;
            processStartInfo.Arguments = "--version";
            processStartInfo.UseShellExecute = false;

            try
            {
                Process process = Process.Start(processStartInfo);
                string processOutput = process.StandardOutput.ReadToEnd();

                return processOutput.StartsWith("R");
            }
            catch
            {
                return false;
            }
        }


        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}