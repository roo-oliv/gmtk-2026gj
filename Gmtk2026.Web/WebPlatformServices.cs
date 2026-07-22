using System;
using System.IO;
using MonoDreams.Platform;

namespace Gmtk2026.Web
{
    /// <summary>
    /// Web (Blazor/WASM) implementation of <see cref="IPlatformServices"/>. The browser sandbox has no
    /// writable host filesystem and no process environment, so reads of game content go through MonoGame's
    /// ContentManager (XNB over HTTP) rather than these methods, the log sink is the browser console,
    /// background work runs inline (WASM is single-threaded), and file writes are no-ops. The head installs
    /// this via PlatformServices.Current before any engine construction (foundation portability premise).
    /// </summary>
    public sealed class WebPlatformServices : IPlatformServices
    {
        public string BaseDirectory => "/";
        public string GetEnvironmentVariable(string name) => null;
        public string CombinePath(params string[] paths) => string.Join("/", paths);
        public bool FileExists(string path) => false;
        public string ReadAllText(string path) => string.Empty;
        public void WriteAllText(string path, string contents) { }
        public void WriteAllBytes(string path, byte[] bytes) { }
        // Web has no source tree to write into; a full head would trigger a browser download.
        // Until that is wired, log a warning and hand the contents back so the caller can surface them
        // (the documented out-of-band fallback). ExportScene's only caller is the level-editor module.
        public string ExportScene(string suggestedFileName, string contents)
        {
            Console.WriteLine($"[WebPlatformServices] ExportScene('{suggestedFileName}') is not wired to a browser download; returning contents to the caller.");
            return contents;
        }
        public void CreateDirectory(string path) { }
        public TextWriter OpenLogWriter(string directory, string fileName) => new ConsoleLogWriter();
        public void WriteLineToConsole(string line) => Console.WriteLine(line);
        public void RunBackground(Action work) => work?.Invoke();

        private sealed class ConsoleLogWriter : TextWriter
        {
            private readonly global::System.Text.StringBuilder _buffer = new();
            public override global::System.Text.Encoding Encoding => global::System.Text.Encoding.UTF8;

            public override void Write(char value)
            {
                if (value == '\n') { Console.WriteLine(_buffer.ToString()); _buffer.Clear(); }
                else if (value != '\r') { _buffer.Append(value); }
            }

            public override void Write(string value)
            {
                if (string.IsNullOrEmpty(value)) return;
                foreach (var c in value) Write(c);
            }
        }
    }
}
