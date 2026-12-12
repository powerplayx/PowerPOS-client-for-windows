using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace PowerPOS.Client
{
    public sealed class PrintTarget
    {
        public string Host = "";
        public int Port = 9100;
        public string Label = "";
    }

    public sealed class LocalPrintJob
    {
        public readonly List<PrintTarget> Printers = new List<PrintTarget>();
        public byte[] Payload = new byte[0];
        public string SourceUrl = "";

        /// <summary>
        /// Parse localprint://print?data=BASE64(JSON {printers:[{host,port,label}],payload:BASE64})
        /// The format is produced by PowerPOS PHP api/native-print.php.
        /// </summary>
        public static LocalPrintJob Parse(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) throw new ArgumentException("The print URL is empty.");
            if (!url.StartsWith("localprint://", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Not a localprint:// URL.");

            string data = QueryValue(url, "data");
            if (string.IsNullOrEmpty(data)) throw new ArgumentException("The print request has no data.");

            string json = null;
            try
            {
                json = Encoding.UTF8.GetString(Convert.FromBase64String(data));
            }
            catch (FormatException)
            {
                // Some callers may hand over an unencoded JSON object instead.
                string direct = Uri.UnescapeDataString(data);
                if (direct.TrimStart().StartsWith("{", StringComparison.Ordinal)) json = direct;
            }
            if (string.IsNullOrEmpty(json)) throw new ArgumentException("The print data is not valid base64 JSON.");

            var serializer = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var root = serializer.Deserialize<Dictionary<string, object>>(json);
            if (root == null) throw new ArgumentException("The print data is empty.");

            var job = new LocalPrintJob { SourceUrl = url };
            object printersValue;
            if (root.TryGetValue("printers", out printersValue) && printersValue is System.Collections.IEnumerable)
            {
                foreach (object item in (System.Collections.IEnumerable)printersValue)
                {
                    PrintTarget target = ReadTarget(item);
                    if (target != null) job.Printers.Add(target);
                }
            }
            if (job.Printers.Count == 0)
                throw new ArgumentException("The print job has no printer targets.");

            object payloadValue;
            if (!root.TryGetValue("payload", out payloadValue) || payloadValue == null)
                throw new ArgumentException("The print job has no ESC/POS payload.");

            string payloadText = Convert.ToString(payloadValue, CultureInfo.InvariantCulture).Trim();
            try
            {
                job.Payload = Convert.FromBase64String(payloadText);
            }
            catch (FormatException)
            {
                throw new ArgumentException("The ESC/POS payload is not valid base64.");
            }
            if (job.Payload.Length == 0) throw new ArgumentException("The ESC/POS payload is empty.");
            return job;
        }

        private static PrintTarget ReadTarget(object item)
        {
            var map = item as Dictionary<string, object>;
            if (map != null)
            {
                string host = Value(map, "host");
                if (string.IsNullOrWhiteSpace(host)) return null;
                int port = 9100;
                string portText = Value(map, "port");
                if (!string.IsNullOrEmpty(portText) && !int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
                    port = 9100;
                if (port < 1 || port > 65535) port = 9100;
                return new PrintTarget
                {
                    Host = host.Trim(),
                    Port = port,
                    Label = Value(map, "label")
                };
            }
            string text = Convert.ToString(item, CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(text)) return null;
            return new PrintTarget { Host = text.Trim(), Port = 9100, Label = "" };
        }

        private static string Value(Dictionary<string, object> map, string key)
        {
            object value;
            return map.TryGetValue(key, out value) && value != null
                ? Convert.ToString(value, CultureInfo.InvariantCulture) : "";
        }

        private static string QueryValue(string url, string key)
        {
            int question = url.IndexOf('?');
            if (question < 0) return null;
            string query = url.Substring(question + 1);
            foreach (string part in query.Split('&'))
            {
                int equals = part.IndexOf('=');
                string name = equals >= 0 ? part.Substring(0, equals) : part;
                if (!string.Equals(Uri.UnescapeDataString(name), key, StringComparison.OrdinalIgnoreCase)) continue;
                string value = equals >= 0 ? part.Substring(equals + 1) : "";
                // A raw base64 '+' must survive application/x-www-form-urlencoded handling.
                value = value.Replace("+", "%2B");
                return Uri.UnescapeDataString(value);
            }
            return null;
        }
    }

    public sealed class PrintResult
    {
        public int Succeeded;
        public int Failed;
        public readonly List<string> Errors = new List<string>();

        public string Summary()
        {
            if (Failed == 0) return "Sent to " + Succeeded + " printer" + (Succeeded == 1 ? "" : "s") + ".";
            return "Sent to " + Succeeded + " printer" + (Succeeded == 1 ? "" : "s") + "; " + Failed + " failed. " +
                   string.Join(" ", Errors.Take(4));
        }
    }

    public static class LocalPrintService
    {
        private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(6);
        private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(8);

        public static async Task<PrintResult> SendAsync(LocalPrintJob job, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (job == null) throw new ArgumentNullException("job");
            var result = new PrintResult();
            foreach (PrintTarget target in job.Printers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await SendOneAsync(target, job.Payload, cancellationToken).ConfigureAwait(false);
                    result.Succeeded++;
                }
                catch (Exception exception)
                {
                    result.Failed++;
                    string label = string.IsNullOrEmpty(target.Label) ? target.Host : target.Label;
                    string message = exception is TimeoutException
                        ? "Timed out connecting to " + label + " (" + target.Host + ":" + target.Port + ")."
                        : "Could not print to " + label + " (" + target.Host + ":" + target.Port + "): " + exception.Message;
                    result.Errors.Add(message);
                }
            }
            return result;
        }

        private static async Task SendOneAsync(PrintTarget target, byte[] payload, CancellationToken cancellationToken)
        {
            using (var client = new TcpClient())
            {
                Task connect = client.ConnectAsync(target.Host, target.Port);
                Task timeout = Task.Delay(ConnectTimeout, cancellationToken);
                Task finished = await Task.WhenAny(connect, timeout).ConfigureAwait(false);
                if (finished != connect)
                {
                    client.Close();
                    throw new TimeoutException();
                }
                await connect.ConfigureAwait(false);
                using (NetworkStream stream = client.GetStream())
                {
                    stream.WriteTimeout = (int)WriteTimeout.TotalMilliseconds;
                    Task write = stream.WriteAsync(payload, 0, payload.Length);
                    Task writeTimeout = Task.Delay(WriteTimeout, cancellationToken);
                    Task written = await Task.WhenAny(write, writeTimeout).ConfigureAwait(false);
                    if (written != write)
                    {
                        client.Close();
                        throw new TimeoutException();
                    }
                    await write.ConfigureAwait(false);
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
