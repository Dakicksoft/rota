# Güvenlik politikası

## Desteklenen sürümler

Güvenlik düzeltmeleri `main` dalına ve en son yayımlanan sürüme yapılır.

## Açık bildirme

Açıkları herkese açık issue olarak yazmayın. [GitHub üzerinden özel bildirim](https://github.com/dakicksoft/rota/security/advisories/new) açın.

Bildirimde etkilenen sürüm ya da commit, yeniden üretme adımları ve olası etki yer alsın. Denemelerinizi kendi kurulumunuzda yapın; canlı `rota.solutions` hizmetinde veya başkasının verisinde sınama yapmayın.

## Kurulumunuzu korumak

- Gerçek anahtarları `appsettings*.json` içine yazmayın; geliştirmede `dotnet user-secrets`, üretimde ortam değişkeni kullanın.
- `ASPNETCORE_ENVIRONMENT=Development` ve `Seed:DemoData=true`, parolası bu depoda yazılı demo hesaplarını oluşturur. İnternete açık kurulumda ikisini de kullanmayın.
- `docker-compose.yml` yalnızca yerel deneme içindir.
