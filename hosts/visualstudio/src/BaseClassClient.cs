// The designer server's requests for an inherited item's base class: the classes the project, its references and its
// packages have, and the Inheritance Picker the server shows as a window of the system. No Visual Studio here: the tests
// drive it with a stand-in server.
using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace WinFormsNT.Designer.VisualStudio
{
    internal static class BaseClassClient
    {
        // No timeout: the first request waits for the project's build, the second for the user.
        private static readonly HttpClient s_http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };

        /// <summary>
        ///  Waits until the server has the project's classes (it builds the project when its sources changed), so that the
        ///  picker opens at once. <paramref name="kind"/>: form or userControl.
        /// </summary>
        public static async Task PrepareAsync(int port, string token, string kind, CancellationToken cancellationToken)
        {
            using (HttpResponseMessage response = await SendAsync(HttpMethod.Get, port, token, "/baseClasses?kind=" + Uri.EscapeDataString(kind), cancellationToken).ConfigureAwait(false))
            {
                await ThrowIfFailedAsync(response).ConfigureAwait(false);
            }
        }

        /// <summary>
        ///  Shows the picker and waits for it: the full name of the chosen class, or null when it was cancelled.
        ///  <paramref name="shown"/> gets the dialog's window handle (on a background thread).
        /// </summary>
        public static async Task<string?> PickAsync(int port, string token, string kind, string itemName, string theme, Action<long> shown, CancellationToken cancellationToken)
        {
            string path = $"/baseClasses/pick?kind={Uri.EscapeDataString(kind)}&name={Uri.EscapeDataString(itemName)}&theme={Uri.EscapeDataString(theme)}";
            using (HttpResponseMessage response = await SendAsync(HttpMethod.Post, port, token, path, cancellationToken).ConfigureAwait(false))
            {
                await ThrowIfFailedAsync(response).ConfigureAwait(false);
                using (StreamReader lines = new StreamReader(await response.Content.ReadAsStreamAsync().ConfigureAwait(false)))
                {
                    string? line;
                    while ((line = await lines.ReadLineAsync().ConfigureAwait(false)) != null)
                    {
                        JObject said = JObject.Parse(line);
                        if (said["dialog"] is JToken dialog && (long)dialog != 0)
                        {
                            shown((long)dialog);
                        }

                        if (said.TryGetValue("baseClass", out JToken? chosen))
                        {
                            return (string?)chosen;
                        }
                    }
                }
            }

            throw new IOException("The designer server stopped before a base class was chosen.");
        }

        private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, int port, string token, string path, CancellationToken cancellationToken)
        {
            using (HttpRequestMessage request = new HttpRequestMessage(method, $"http://127.0.0.1:{port}{path}"))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                return await s_http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            }
        }

        private static async Task ThrowIfFailedAsync(HttpResponseMessage response)
        {
            if (!response.IsSuccessStatusCode)
            {
                string reason = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                throw new InvalidOperationException(reason.Length > 0 ? reason : $"The designer server answered {(int)response.StatusCode}.");
            }
        }
    }
}
