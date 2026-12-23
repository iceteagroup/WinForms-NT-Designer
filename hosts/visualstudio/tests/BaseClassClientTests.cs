// The requests for an inherited item's base class, against a stand-in server.
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace WinFormsNT.Designer.VisualStudio.Tests
{
    public sealed class BaseClassClientTests : IDisposable
    {
        private readonly HttpListener _listener = new HttpListener();
        private readonly int _port = FreePort();
        private readonly List<string> _requests = new List<string>();

        public BaseClassClientTests()
        {
            _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
            _listener.Start();
        }

        public void Dispose() => _listener.Close();

        private static int FreePort()
        {
            TcpListener free = new TcpListener(IPAddress.Loopback, 0);
            free.Start();
            int port = ((IPEndPoint)free.LocalEndpoint).Port;
            free.Stop();
            return port;
        }

        /// <summary>Answers one request with the lines, waiting for <paramref name="between"/> after the first.</summary>
        private async Task AnswerAsync(int status, Task? between, params string[] lines)
        {
            HttpListenerContext context = await _listener.GetContextAsync();
            _requests.Add($"{context.Request.HttpMethod} {context.Request.RawUrl} {context.Request.Headers["Authorization"]}");
            context.Response.StatusCode = status;
            context.Response.SendChunked = true;
            for (int i = 0; i < lines.Length; i++)
            {
                if (i == 1 && between != null)
                {
                    await between;
                }

                byte[] line = Encoding.UTF8.GetBytes(lines[i] + "\n");
                await context.Response.OutputStream.WriteAsync(line, 0, line.Length);
                await context.Response.OutputStream.FlushAsync();
            }

            context.Response.Close();
        }

        [Fact]
        public async Task TellsThePickersWindowBeforeTheChoice()
        {
            TaskCompletionSource<long> shown = new TaskCompletionSource<long>();
            // The choice is sent only once the window was told: a client that waited for the whole answer would hang here.
            Task answer = AnswerAsync(200, shown.Task, "{\"dialog\":4711}", "{\"baseClass\":\"App.BaseForm\"}");
            Task<string?> picking = BaseClassClient.PickAsync(_port, "secret", "form", "Form 2", "dark", handle => shown.TrySetResult(handle), CancellationToken.None);
            Assert.Same(picking, await Task.WhenAny(picking, Task.Delay(20000)));
            Assert.Equal("App.BaseForm", await picking);
            Assert.Equal(4711, await shown.Task);
            await answer;
            Assert.Equal(new[] { "POST /baseClasses/pick?kind=form&name=Form%202&theme=dark Bearer secret" }, _requests);
        }

        [Fact]
        public async Task ACancelledPickerChoosesNothing()
        {
            Task answer = AnswerAsync(200, null, "{\"dialog\":1}", "{\"baseClass\":null}");
            Assert.Null(await BaseClassClient.PickAsync(_port, "secret", "userControl", "UserControl2", "light", _ => { }, CancellationToken.None));
            await answer;
        }

        [Fact]
        public async Task SaysWhyTheServerRefused()
        {
            Task answer = AnswerAsync(409, null, "The picker is open already.");
            InvalidOperationException refused = await Assert.ThrowsAsync<InvalidOperationException>(() => BaseClassClient.PrepareAsync(_port, "secret", "form", CancellationToken.None));
            Assert.Equal("The picker is open already.", refused.Message.Trim());
            await answer;
            Assert.Equal(new[] { "GET /baseClasses?kind=form Bearer secret" }, _requests);
        }

        [Fact]
        public async Task AServerThatStopsIsAFailure()
        {
            Task answer = AnswerAsync(200, null, "{\"dialog\":1}");
            await Assert.ThrowsAsync<IOException>(() => BaseClassClient.PickAsync(_port, "secret", "form", "Form2", "light", _ => { }, CancellationToken.None));
            await answer;
        }
    }
}
