using System.Net.Http.Headers;
using System.Net.WebSockets;

namespace Cotton.Server.IntegrationTests
{
    [Explicit("Inspect cross-session notifications for file and folder mutations")]
    [NonParallelizable]
    public class SessionMutationProbe : FileEndpointTestBase
    {
        [Test]
        public async Task TwoSessions()
        {
            _client!.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await LoginAsync());
            NodeDto root = (await _client.GetFromJsonAsync<NodeDto>("/api/v1/layouts/resolver"))!;
            string second = await LoginAsync();
            Assert.That(_client.DefaultRequestHeaders.Authorization.Parameter == second, Is.False);
            WebSocketClient listener = _factory!.Server.CreateWebSocketClient();
            listener.ConfigureRequest = req => req.Headers.Authorization = "Bearer " + second;
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(40));
            CancellationToken ct = timeout.Token;
            using WebSocket socket = await listener.ConnectAsync(new Uri("ws://localhost/api/v1/hub/events"), ct);
            await socket.SendAsync(Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e").AsMemory(), WebSocketMessageType.Text, true, ct);
            byte[] buffer = new byte[65536];
            ValueWebSocketReceiveResult ack = await socket.ReceiveAsync(buffer.AsMemory(),ct);
            Assert.That(Encoding.UTF8.GetString(buffer,0,ack.Count), Does.StartWith("{}"));
            async Task Observe(string step)
            {
                NodeDto marker = await CreateFolderAsync(root.Id,"marker-" + step);
                List<string> targets = [];
                while (true)
                {
                    ValueWebSocketReceiveResult received = await socket.ReceiveAsync(buffer.AsMemory(),ct);
                    Assert.That(received.MessageType, Is.EqualTo(WebSocketMessageType.Text));
                    foreach (string message in Encoding.UTF8.GetString(buffer, 0, received.Count).Split('\u001e', StringSplitOptions.RemoveEmptyEntries))
                    {
                        using JsonDocument doc = JsonDocument.Parse(message);
                        if (!doc.RootElement.TryGetProperty("target", out JsonElement target)) continue;
                        if (message.Contains(marker.Id.ToString(), StringComparison.OrdinalIgnoreCase))
                        {
                            TestContext.Progress.WriteLine($"OBS {step} => {targets.Count} {string.Join(", ",targets)}");
                            return;
                        }
                        JsonElement payload = doc.RootElement.GetProperty("arguments")[0];
                        targets.Add(target.GetString() + "(" + string.Join(",",payload.EnumerateObject().Select(x=>x.Name).Where(x=>x.EndsWith("id",StringComparison.OrdinalIgnoreCase))) + ")");
                    }
                }
            }
            NodeDto a = await CreateFolderAsync(root.Id,"a");
            NodeDto b = await CreateFolderAsync(root.Id,"b");
            await Observe("create");
            NodeFileManifestDto file = await UploadTextFileAsync(a,"x.txt","test");
            await Observe("upload");
            await UpdateTextFileAsync(file,a,"updated");
            await Observe("update");
            (await _client.PatchAsJsonAsync($"/api/v1/files/{file.Id}/rename", new RenameFileRequestDto{Name = "y.txt"})).EnsureSuccessStatusCode();
            (await _client.PatchAsJsonAsync($"/api/v1/layouts/nodes/{b.Id}/rename", new RenameNodeRequestDto{Name = "c"})).EnsureSuccessStatusCode();
            await Observe("rename");
            (await _client.PostAsJsonAsync($"/api/v1/files/{file.Id}/copy",new {parentId=root.Id})).EnsureSuccessStatusCode();
            (await _client.PostAsJsonAsync($"/api/v1/layouts/nodes/{a.Id}/copy",new {parentId=b.Id})).EnsureSuccessStatusCode();
            await Observe("copy");
            (await _client.PatchAsJsonAsync($"/api/v1/files/{file.Id}/move",new {parentId=b.Id})).EnsureSuccessStatusCode();
            (await _client.PatchAsJsonAsync($"/api/v1/layouts/nodes/{b.Id}/move",new {parentId=a.Id})).EnsureSuccessStatusCode();
            await Observe("move");
            (await _client.DeleteAsync($"/api/v1/files/{file.Id}")).EnsureSuccessStatusCode();
            await Observe("single-delete");
            (await _client.PostAsJsonAsync($"/api/v1/files/{file.Id}/restore", new {})).EnsureSuccessStatusCode();
            await Observe("single-restore");
            NodeFileManifestDto extra = await UploadTextFileAsync(root,"extra.txt","test2");
            await Observe("prepare");
            List<BatchItemRequestDto> items = [ new(){Id=a.Id,Kind=BatchItemKind.Folder},new(){Id=extra.Id,Kind=BatchItemKind.File} ];
            async Task Batch(string step, string method, bool permanent)
            {
                using HttpResponseMessage reply = await _client.PostAsJsonAsync("/api/v1/items/" + method, new BatchItemsRequestDto { Items = items, SkipTrash = permanent });
                reply.EnsureSuccessStatusCode();
                List<BatchItemResultDto> results=(await reply.Content.ReadFromJsonAsync<List<BatchItemResultDto>>())!;
                Assert.That(results.Count,Is.EqualTo(2));
                Assert.That(results.All(r=>!r.Failed && (method=="restore" || r.Deleted)),Is.True);
                await Observe(step);
            }
            await Batch("to-trash","delete",false);
            await Batch("from-trash","restore",false);
            await Batch("to-trash-again","delete",false);
            await Batch("permanent","delete",true);
            NodeDto source = await CreateFolderAsync(root.Id, "incoming");
            NodeDto dest = await CreateFolderAsync(root.Id, "dest");
            NodeDto empty = await CreateFolderAsync(root.Id, "empty");
            await Observe("merge-prep");
            (await _client.DeleteAsync($"/api/v1/layouts/nodes/{empty.Id}?skipTrash=true&onlyIfEmpty=true")).EnsureSuccessStatusCode();
            await Observe("merge-cleanup");
            foreach (string kind in new[]{"copy","move","COPY","MOVE"})
            {
                string name = "file-" + Guid.NewGuid().ToString("N") + ".txt";
                NodeFileManifestDto incoming = await UploadTextFileAsync(source,name, "new");
                NodeFileManifestDto original = await UploadTextFileAsync(dest,name,"old");
                await Observe("before-" + kind + "-" + name);
                if (kind == "copy" || kind == "move")
                {
                    using HttpRequestMessage request = new(kind=="copy" ? HttpMethod.Post : HttpMethod.Patch, $"/api/v1/files/{incoming.Id}/{kind}");
                    request.Content = JsonContent.Create(new {parentId=dest.Id,overwrite=true});
                    (await _client.SendAsync(request)).EnsureSuccessStatusCode();
                }
                else
                {
                    using HttpRequestMessage request = new(new HttpMethod(kind), "/api/v1/webdav/incoming/" + name);
                    string token = await GetWebDavTokenAsync();
                    request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("testuser:" + token)));
                    request.Headers.Add("Destination", "http://localhost/api/v1/webdav/dest/" + name);
                    request.Headers.Add("Overwrite","T");
                    (await _client.SendAsync(request)).EnsureSuccessStatusCode();
                }
                await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
                CottonDbContext db = scope.ServiceProvider.GetRequiredService<CottonDbContext>();
                Assert.That(await db.NodeFiles.AnyAsync(f=>f.Id==original.Id && f.Node.Type==NodeType.Trash), Is.True);
                await Observe("overwrite-" + kind + "-" + name);
            }
            await Observe("end");
            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure,"done",ct);
        }
    }
}
