using System;
using System.Windows.Forms;

namespace SduiPoC.WinForms
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--selftest")
            {
                // Chế độ kiểm chứng tự động (dùng cho CI / kiểm thử hồi quy).
                string testUrl = args.Length > 1 ? args[1] : "http://localhost:5080";
                string testUser = args.Length > 2 ? args[2] : "editor";
                string reportPath = args.Length > 3 ? args[3] : "selftest-report.txt";
                Environment.ExitCode = SelfTest.Run(testUrl, testUser, reportPath);
                return;
            }

            // Cách chạy: SduiPoC.WinForms.exe [baseUrl] [demoUser] [previewVersion]
            // Ví dụ:     SduiPoC.WinForms.exe http://localhost:5080 editor
            //            SduiPoC.WinForms.exe http://localhost:5080 admin 1.1.0
            string baseUrl = args.Length > 0 ? args[0] : "http://localhost:5080";
            string user = args.Length > 1 ? args[1] : "admin";
            string previewVersion = args.Length > 2 ? args[2] : null;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            var client = new SduiClient(baseUrl, user);
            client.PreviewVersion = previewVersion;
            Application.Run(new ShellForm(client));
        }
    }
}
