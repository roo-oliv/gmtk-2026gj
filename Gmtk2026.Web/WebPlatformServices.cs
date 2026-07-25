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
    ///
    /// <para><b>The URL's query string stands in for the process environment</b> (see
    /// <see cref="SetEnvironment"/>): <c>?MONODREAMS_PROFILE=1&amp;MONODREAMS_SEED=42</c> reaches
    /// <see cref="GetEnvironmentVariable"/> exactly as the shell variables do on desktop, so every
    /// switch the game already has — per-system profiling, a pinned world seed, an authored scene —
    /// works in a browser too. Without it the web build has no way to turn any of them on, which is
    /// precisely the position we were in while "web is slow" was unmeasurable.</para>
    /// </summary>
    public sealed class WebPlatformServices : IPlatformServices
    {
        private static System.Collections.Generic.Dictionary<string, string> _environment;

        /// <summary>Installs the query-string-derived environment (the head calls this at boot with
        /// the page URL). Keys are matched case-insensitively, values URL-decoded.</summary>
        public static void SetEnvironment(string url)
        {
            var environment = new System.Collections.Generic.Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
            var query = url?.IndexOf('?') is int index and >= 0 ? url.Substring(index + 1) : null;
            if (!string.IsNullOrEmpty(query))
            {
                foreach (var pair in query.Split('&'))
                {
                    if (pair.Length == 0) continue;
                    var equals = pair.IndexOf('=');
                    var key = equals < 0 ? pair : pair.Substring(0, equals);
                    var value = equals < 0 ? "1" : Uri.UnescapeDataString(pair.Substring(equals + 1));
                    environment[Uri.UnescapeDataString(key)] = value;
                }
            }
            _environment = environment;
            if (environment.Count > 0)
                Console.WriteLine($"[WebPlatformServices] environment from the URL: " +
                                  string.Join(", ", environment.Keys));
        }

        public string BaseDirectory => "/";

        public string GetEnvironmentVariable(string name) =>
            _environment != null && _environment.TryGetValue(name, out var value) ? value : null;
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
        // NULL on purpose: WriteLineToConsole already puts every log line on the browser console, and
        // returning a console-backed writer as well logged EVERY line twice — doubling the cost of the
        // slowest sink there is (a console.log crosses into the host per call; a world bake emits
        // hundreds of lines). See also the log LEVEL, which GameRoot defaults to Info on web.
        public TextWriter OpenLogWriter(string directory, string fileName) => null;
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
