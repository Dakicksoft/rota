var builder = DistributedApplication.CreateBuilder(args);

var apiService = builder.AddProject<Projects.Rota_Api>("apiservice");

// Konsol bağımsız WebAssembly: kendi statik sunucusuyla açılıyor.
builder.AddProject<Projects.Rota_ClientApp>("console")
    .WithExternalHttpEndpoints()
    .WithReference(apiService)
    .WaitFor(apiService);

builder.Build().Run();
