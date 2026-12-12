using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace PowerPOS.Client
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            Log.Write("Main start");
            AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
            {
                try
                {
                    System.IO.File.AppendAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "client.log"),
                        DateTime.Now + " Unhandled: " + e.ExceptionObject + Environment.NewLine);
                }
                catch (Exception) { }
            };
            string url = MainForm.DefaultUrl;
            url = LoadConfiguredUrl(url);
            foreach (string arg in args)
            {
                if (arg.StartsWith("--url=", StringComparison.OrdinalIgnoreCase))
                    url = arg.Substring("--url=".Length);
            }
            string environmentUrl = Environment.GetEnvironmentVariable("POWERPOS_URL");
            if (!string.IsNullOrWhiteSpace(environmentUrl)) url = environmentUrl;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                MessageBox.Show(e.Exception.Message, "PowerPOS client for window",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            Application.Run(new MainForm(url));
        }

        private static string LoadConfiguredUrl(string fallback)
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            foreach (string name in new string[] { "setting.json", "settings.json" })
            {
                string path = Path.Combine(baseDirectory, name);
                if (!File.Exists(path)) continue;
                try
                {
                    Dictionary<string, object> values =
                        new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
                    if (values == null) continue;
                    foreach (KeyValuePair<string, object> item in values)
                    {
                        if (!string.Equals(item.Key, "homepage", StringComparison.OrdinalIgnoreCase)) continue;
                        string candidate = Convert.ToString(item.Value);
                        Uri parsed;
                        if (!string.IsNullOrWhiteSpace(candidate)
                            && Uri.TryCreate(candidate.Trim(), UriKind.Absolute, out parsed)
                            && (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps))
                        {
                            return parsed.AbsoluteUri;
                        }
                    }
                }
                catch (Exception)
                {
                    // A malformed or unreadable file falls back to the built-in URL.
                }
            }
            return fallback;
        }
    }
}
