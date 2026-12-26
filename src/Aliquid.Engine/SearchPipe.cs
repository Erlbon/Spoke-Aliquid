// Moved to Spoke-Aliquid on 11 Dec 2026 from Roda (src/Roda.Search/SearchPipe.cs); the dates and cards below are Roda's.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace Aliquid.Engine
{
    /// <summary>One request line from Roda (or the search window) to the desktop helper.</summary>
    public sealed class PipeRequest
    {
        /// <summary>"search", "status" or "stop".</summary>
        public string Op { get; set; }
        public SearchQuery Query { get; set; }
    }

    public sealed class PipeResponse
    {
        public SearchResult Result { get; set; }
        public List<DriveStatus> Drives { get; set; }
        public string Error { get; set; }
    }

    /// <summary>
    /// The local pipe between the unelevated Roda and the elevated RodaSearchHost (822A). The pipe's name carries the
    /// user's SID, and its access list lets only that user (and SYSTEM) open it. One JSON line each way per connection.
    /// </summary>
    public static class SearchPipe
    {
        public static readonly JsonSerializerOptions Json = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        /// <summary>
        /// Tests only: added to the pipe's name and to the helper's single-instance mutex (RodaSearchHost --suffix), so a
        /// test's own helper never meets the user's running one. Empty in Roda itself.
        /// </summary>
        public static string NameSuffix { get; set; } = "";

        public static string NameFor(SecurityIdentifier user) => "Roda.Search." + user.Value + NameSuffix;

        public static string NameForCurrentUser()
        {
            using var id = WindowsIdentity.GetCurrent();
            return NameFor(id.User);
        }

        /// <summary>Sends one request; null when the helper is not running or did not answer in time.
        /// The time is long: a helper at rest has its memory taken out by Windows, and its first answer can take 20 seconds.</summary>
        public static PipeResponse Ask(PipeRequest request, int connectTimeoutMs = 400, int readTimeoutMs = 60000)
        {
            try
            {
                using var pipe = new NamedPipeClientStream(".", NameForCurrentUser(), PipeDirection.InOut, PipeOptions.None,
                    TokenImpersonationLevel.Impersonation);
                pipe.Connect(connectTimeoutMs);
                var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
                writer.WriteLine(JsonSerializer.Serialize(request, Json));
                var reader = new StreamReader(pipe, new UTF8Encoding(false), false, 65536, leaveOpen: true);
                string line = reader.ReadLineAsync().WaitAsync(TimeSpan.FromMilliseconds(readTimeoutMs)).GetAwaiter().GetResult();
                return line == null ? null : JsonSerializer.Deserialize<PipeResponse>(line, Json);
            }
            catch (TimeoutException) { return null; }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (JsonException) { return null; }
        }

        public static bool HostRunning() => Ask(new PipeRequest { Op = "status" }) != null;
    }
}
