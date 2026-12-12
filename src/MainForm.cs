using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace PowerPOS.Client
{
    public sealed class MainForm : Form
    {
        public const string DefaultUrl = "https://powerplayx.com/PowerPOS/";
        private const string AppName = "PowerPOS client for window";

        private readonly string _startUrl;
        private readonly WebView2 _webView;
        private readonly ToolStripStatusLabel _status;
        private readonly SemaphoreSlim _printGate = new SemaphoreSlim(1, 1);
        private bool _initialized;

        public MainForm(string startUrl)
        {
            _startUrl = string.IsNullOrWhiteSpace(startUrl) ? DefaultUrl : startUrl.Trim();
            Text = AppName;
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(900, 600);
            Rectangle workArea = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(1440, Math.Max(900, workArea.Width - 20)),
                Math.Min(900, Math.Max(600, workArea.Height - 20)));
            WindowState = FormWindowState.Maximized;
            BackColor = Color.White;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            var statusStrip = new StatusStrip();
            statusStrip.SizingGrip = false;
            statusStrip.BackColor = Color.FromArgb(245, 243, 238);
            _status = new ToolStripStatusLabel("Starting WebView2…");
            _status.Spring = true;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.ForeColor = Color.FromArgb(122, 131, 142);
            statusStrip.Items.Add(_status);

            _webView = new WebView2();
            _webView.Dock = DockStyle.Fill;
            _webView.DefaultBackgroundColor = Color.White;
            Controls.Add(_webView);
            Controls.Add(statusStrip);

            Shown += async delegate { await InitializeAsync(); };
            FormClosed += delegate { try { _webView.Dispose(); } catch (Exception) { } };
        }

        private async Task InitializeAsync()
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                string version = CoreWebView2Environment.GetAvailableBrowserVersionString();
                SetStatus("WebView2 " + version + " · loading PowerPOS…", Color.FromArgb(122, 131, 142));

                string dataFolder = Environment.GetEnvironmentVariable("POWERPOS_CLIENT_DATA");
                if (string.IsNullOrWhiteSpace(dataFolder))
                {
                    dataFolder = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "PowerPOS Client", "WebView2");
                }
                Directory.CreateDirectory(dataFolder);

                CoreWebView2Environment environment = await CoreWebView2Environment.CreateAsync(null, dataFolder, null);
                await _webView.EnsureCoreWebView2Async(environment);
                CoreWebView2 core = _webView.CoreWebView2;

                string userAgent = core.Settings.UserAgent;
                if (string.IsNullOrWhiteSpace(userAgent))
                    userAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
                if (userAgent.IndexOf("PowerPOSOnline", StringComparison.OrdinalIgnoreCase) < 0)
                    core.Settings.UserAgent = userAgent + " PowerPOSOnline/1.0";

                core.Settings.AreDevToolsEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = true;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;

                await core.AddScriptToExecuteOnDocumentCreatedAsync(
                    "window.__POWERPOS_CLIENT__ = 'windows';\n" +
                    "window.__POWERPOS_CLIENT_VERSION__ = '1.0';\n");

                core.WebMessageReceived += OnWebMessageReceived;
                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += OnNewWindowRequested;
                core.PermissionRequested += OnPermissionRequested;
                core.ProcessFailed += delegate(object sender, CoreWebView2ProcessFailedEventArgs e)
                {
                    SetStatus("WebView2 process problem: " + e.ProcessFailedKind, Color.FromArgb(199, 63, 68));
                };
                core.DocumentTitleChanged += delegate
                {
                    Text = AppName;
                };

                _webView.Source = new Uri(_startUrl);
            }
            catch (Exception exception)
            {
                SetStatus("WebView2 could not start.", Color.FromArgb(199, 63, 68));
                MessageBox.Show(this,
                    "PowerPOS client could not start the embedded browser.\n\n" +
                    "Install the Microsoft Edge WebView2 Runtime, then open the client again.\n\n" +
                    "https://go.microsoft.com/fwlink/p/?LinkId=2124703\n\n" + exception.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            if (IsLocalPrint(e.Uri))
            {
                e.Cancel = true;
                HandleLocalPrint(e.Uri);
            }
        }

        private void OnWebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                string message;
                try { message = e.TryGetWebMessageAsString(); }
                catch (Exception) { message = e.WebMessageAsJson; }
                if (string.IsNullOrWhiteSpace(message)) return;
                message = message.Trim();

                if (message.StartsWith("localprint://", StringComparison.OrdinalIgnoreCase))
                {
                    HandleLocalPrint(message);
                    return;
                }
                if (!message.StartsWith("{", StringComparison.Ordinal)) return;

                var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var data = serializer.Deserialize<Dictionary<string, object>>(message);
                if (data == null) return;
                object type;
                if (!data.TryGetValue("type", out type) || !string.Equals(Convert.ToString(type), "localprint", StringComparison.OrdinalIgnoreCase))
                    return;
                object url;
                if (data.TryGetValue("url", out url) && url != null)
                {
                    string value = Convert.ToString(url);
                    if (IsLocalPrint(value)) HandleLocalPrint(value);
                }
            }
            catch (Exception exception)
            {
                SetStatus("Print message error: " + exception.Message, Color.FromArgb(199, 63, 68));
            }
        }

        private void OnNewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            if (IsLocalPrint(e.Uri))
            {
                e.Handled = true;
                HandleLocalPrint(e.Uri);
                return;
            }
            try
            {
                var target = new Uri(e.Uri);
                var source = _webView.CoreWebView2 == null ? null : new Uri(_webView.CoreWebView2.Source);
                if (source != null && string.Equals(target.Host, source.Host, StringComparison.OrdinalIgnoreCase))
                {
                    e.Handled = true;
                    _webView.CoreWebView2.Navigate(e.Uri);
                }
                else
                {
                    e.Handled = true;
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri) { UseShellExecute = true });
                }
            }
            catch (Exception) { }
        }

        private void OnPermissionRequested(object sender, CoreWebView2PermissionRequestedEventArgs e)
        {
            // The register uses the camera for barcode scanning.
            if (e.PermissionKind == CoreWebView2PermissionKind.Camera)
                e.State = CoreWebView2PermissionState.Allow;
        }

        private static bool IsLocalPrint(string url)
        {
            return !string.IsNullOrEmpty(url) &&
                   url.StartsWith("localprint://", StringComparison.OrdinalIgnoreCase);
        }

        private async void HandleLocalPrint(string url)
        {
            await _printGate.WaitAsync();
            try
            {
                LocalPrintJob job = LocalPrintJob.Parse(url);
                SetStatus("Sending " + job.Payload.Length + " bytes to " + job.Printers.Count + " printer(s)…",
                    Color.FromArgb(45, 98, 183));
                PrintResult result = await LocalPrintService.SendAsync(job);
                SetStatus(result.Summary(), result.Failed == 0 ? Color.FromArgb(18, 133, 111) : Color.FromArgb(199, 63, 68));
                if (result.Failed > 0)
                {
                    MessageBox.Show(this, result.Summary(), AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            catch (Exception exception)
            {
                SetStatus("Print failed: " + exception.Message, Color.FromArgb(199, 63, 68));
                MessageBox.Show(this, "The customer bill could not be printed.\n\n" + exception.Message,
                    AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                _printGate.Release();
            }
        }

        private void SetStatus(string text, Color color)
        {
            if (IsDisposed) return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(delegate { SetStatus(text, color); }));
                return;
            }
            _status.Text = text;
            _status.ForeColor = color;
        }
    }
}
