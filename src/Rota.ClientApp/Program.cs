using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Rota.ClientApp;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Logging.SetMinimumLevel(
    builder.HostEnvironment.IsDevelopment() ? LogLevel.Information : LogLevel.Warning);

// Konsol bağımsız bir WebAssembly uygulaması: kendi index.html'ini kullanıyor ve
// statik dosya olarak dağıtılıyor (portal ve vitrinle aynı kalıp). Bu kayıtlar
// eskiden #if STANDALONE arkasındaydı çünkü Rota.WebApp adında ayrı bir ASP.NET
// host'u da vardı ve kök bileşenleri o kaydediyordu. İki host bir arada, iki ayrı
// sayfa iskeletinin (index.html ve App.razor) birlikte güncellenmesini zorunlu
// kılıyordu; biri değişip öteki unutulduğunda fark sessizce ortaya çıkıyordu.
// Host kaldırıldı, koşul da kalktı.
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");
// register the cookie handler
builder.Services.AddCoreServices(builder.Configuration);
builder.Services.AddHttpClients(builder.Configuration);
builder.Services.AddAuthenticationAndLocalization(builder.Configuration);
var app = builder.Build();

await app.InitializeCultureAsync();

await app.RunAsync();

