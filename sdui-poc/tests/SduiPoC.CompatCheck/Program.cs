using System;
using System.IO;
using System.Text;
using SduiPoC.WinForms;

namespace SduiPoC.CompatCheck
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string baseUrl = args.Length > 0 ? args[0] : "http://localhost:5080";
            string reportPath = args.Length > 1
                ? args[1]
                : Path.Combine(Path.GetTempPath(), "sduipoc-compat-report.txt");

            int exitCode = SelfTest.Run(baseUrl, "editor", reportPath);
            try
            {
                Console.OutputEncoding = Encoding.UTF8;
            }
            catch (Exception)
            {
            }
            if (File.Exists(reportPath))
            {
                Console.WriteLine(File.ReadAllText(reportPath, Encoding.UTF8));
            }
            else
            {
                Console.WriteLine("(không có report tại " + reportPath + ")");
            }
            return exitCode;
        }
    }
}
