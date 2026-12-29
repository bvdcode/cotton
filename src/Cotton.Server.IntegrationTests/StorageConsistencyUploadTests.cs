// SPDX-License-Identifier: MIT
// Copyright (c) 2025–2026 Vadim Belov <https://belov.us>

namespace Cotton.Server.IntegrationTests
{
    [NonParallelizable]
    public class StorageConsistencyUploadTests : FileEndpointTestBase
    {
        private static readonly string _content = new('x', 5000);

        [Test]
        public async Task UploadAfterOrphanRegistration_RestoresActualContentSize()
        {
            await AuthenticateAsync();
            NodeDto root = (await _client!.GetFromJsonAsync<NodeDto>("/api/v1/layouts/resolver"))!;
            string hash = Hasher.ToHexStringHash(Hasher.HashData(Encoding.UTF8.GetBytes(_content)));
            await RegisterOrphanAsync(hash);

            bool available = await _client.GetFromJsonAsync<bool>($"/api/v1/chunks/{hash}/exists");
            NodeFileManifestDto file = await UploadTextFileAsync(root, "file.txt", _content);
            string downloaded = await _client.GetStringAsync($"/api/v1/files/{file.Id}/content");

            Assert.Multiple(() =>
            {
                Assert.That(available, Is.False);
                Assert.That(file.SizeBytes, Is.EqualTo(_content.Length));
                Assert.That(downloaded, Is.EqualTo(_content));
            });
        }

        private async Task RegisterOrphanAsync(string storageKey)
        {
            await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
            IStoragePipeline storage = scope.ServiceProvider.GetRequiredService<IStoragePipeline>();
            using MemoryStream content = new(Encoding.UTF8.GetBytes(_content));
            await storage.WriteAsync(storageKey, content);
            StorageConsistencyJob job = ActivatorUtilities.CreateInstance<StorageConsistencyJob>(scope.ServiceProvider);
            await job.RunOnceAsync();
        }

        private async Task AuthenticateAsync()
        {
            _client!.DefaultRequestHeaders.Authorization = new("Bearer", await LoginAsync());
        }
    }
}
