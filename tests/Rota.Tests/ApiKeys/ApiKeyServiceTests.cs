using Rota.Application.Common.Interfaces;
using Rota.Domain.Entities;
using Rota.Domain.Enums;
using Rota.Infrastructure.Services;

namespace Rota.Tests.ApiKeys;

[TestFixture]
public sealed class ApiKeyServiceTests
{
    private readonly IApiKeyService _service = new ApiKeyService();

    [Test]
    public void Generate_test_env_produces_rota_test_prefix_and_consistent_display_prefix()
    {
        var generated = _service.Generate(ApiKeyEnvironment.Test);

        Assert.Multiple(() =>
        {
            Assert.That(generated.FullKey, Does.StartWith("rota_test_"));
            Assert.That(generated.Prefix, Is.EqualTo(generated.FullKey[..20]));
            Assert.That(generated.FullKey, Does.StartWith(generated.Prefix));
        });
    }

    [Test]
    public void Generate_live_env_produces_rota_live_prefix()
    {
        Assert.That(_service.Generate(ApiKeyEnvironment.Live).FullKey, Does.StartWith("rota_live_"));
    }

    [Test]
    public void Generated_hash_equals_compute_hash_of_full_key()
    {
        var generated = _service.Generate(ApiKeyEnvironment.Test);
        Assert.That(_service.ComputeHash(generated.FullKey), Is.EqualTo(generated.Hash));
    }

    [Test]
    public void Two_generated_keys_are_unique()
    {
        var a = _service.Generate(ApiKeyEnvironment.Test);
        var b = _service.Generate(ApiKeyEnvironment.Test);
        Assert.That(a.FullKey, Is.Not.EqualTo(b.FullKey));
    }

    [Test]
    public void Compute_hash_is_deterministic_and_case_sensitive()
    {
        Assert.Multiple(() =>
        {
            Assert.That(_service.ComputeHash("rota_test_abc"), Is.EqualTo(_service.ComputeHash("rota_test_abc")));
            Assert.That(_service.ComputeHash("rota_test_abc"), Is.Not.EqualTo(_service.ComputeHash("rota_test_ABC")));
        });
    }
}

[TestFixture]
public sealed class ApiKeyEntityTests
{
    private static ApiKey NewKey(DateTime? expiresAt = null) =>
        ApiKey.Create("Anahtar", ApiKeyEnvironment.Test, "admin", "rota_test_display", [1, 2, 3], expiresAt);

    [Test]
    public void New_key_is_usable()
    {
        Assert.That(NewKey().IsUsable(DateTime.UtcNow), Is.True);
    }

    [Test]
    public void Revoked_key_is_not_usable()
    {
        var key = NewKey();
        key.Revoke();
        Assert.That(key.IsUsable(DateTime.UtcNow), Is.False);
    }

    [Test]
    public void Expired_key_is_not_usable()
    {
        var now = DateTime.UtcNow;
        Assert.That(NewKey(expiresAt: now.AddHours(-1)).IsUsable(now), Is.False);
    }

    [Test]
    public void Role_slug_is_normalised_to_lowercase()
    {
        var key = ApiKey.Create("k", ApiKeyEnvironment.Test, "ADMIN", "rota_test_display", [1]);
        Assert.That(key.Role, Is.EqualTo("admin"));
    }
}
