using System;
using System.IO;
using System.Text;

namespace PowerPOS.Client
{
    internal static class Log
    {
        private static readonly object Gate = new object();
        public static void Write(string message)
        {
            try
            {
                lock (Gate)
                {
                    File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "client.log"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine,
                        new UTF8Encoding(true));
                }
            }
            catch (Exception) { }
        }
    }
}
