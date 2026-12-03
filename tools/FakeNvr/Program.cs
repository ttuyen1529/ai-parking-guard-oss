// FakeNvr: giả lập đầu ghi Hikvision ISAPI và Dahua CGI bằng cách phát lại fixture.
// Chạy: dotnet run --project tools/FakeNvr -- --urls http://127.0.0.1:8650
await FakeNvr.FakeNvrApp.Build(args).RunAsync().ConfigureAwait(false);
