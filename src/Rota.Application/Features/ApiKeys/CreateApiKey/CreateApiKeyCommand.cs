using FluentValidation;
using Mediator;
using Rota.Application.Common.Interfaces;
using Rota.Application.Common.Security;
using Rota.Application.Pipeline;
using Rota.Domain.Entities;
using Rota.Domain.Enums;

namespace Rota.Application.Features.ApiKeys.CreateApiKey;

/// <summary>Yeni API anahtarı oluşturur. Tam anahtar (<see cref="CreateApiKeyResult.Key"/>) yalnızca
/// yanıtta bir kez döner; sunucuda yalnızca hash saklanır.</summary>
public sealed record CreateApiKeyCommand(string Name, ApiKeyEnvironment Environment, string Role, DateTime? ExpiresAt)
    : IRequest<CreateApiKeyResult>, IRequiresValidation;

public sealed record CreateApiKeyResult(
    Guid Id, string Name, string Prefix, string Key, string Role, ApiKeyEnvironment Environment);

public sealed class CreateApiKeyValidator : AbstractValidator<CreateApiKeyCommand>
{
    public CreateApiKeyValidator()
    {
        RuleFor(x => x.Name).NotEmpty().WithMessage("Anahtar adı zorunludur.").MaximumLength(128);
        RuleFor(x => x.Role)
            .NotEmpty()
            .Must(r => SystemRoles.All.Any(sr => sr.Name.Equals(r, StringComparison.OrdinalIgnoreCase)))
            .WithMessage("Geçersiz rol. Yerleşik rollerden biri olmalı.");
        RuleFor(x => x.ExpiresAt)
            .Must(d => d is null || d > DateTime.UtcNow)
            .WithMessage("Son kullanma tarihi gelecekte olmalı.");
    }
}

internal sealed class CreateApiKeyHandler(IApplicationDbContext db, IApiKeyService apiKeyService)
    : IRequestHandler<CreateApiKeyCommand, CreateApiKeyResult>
{
    public async ValueTask<CreateApiKeyResult> Handle(CreateApiKeyCommand request, CancellationToken cancellationToken)
    {
        var generated = apiKeyService.Generate(request.Environment);

        // CompanyId, kayıt sırasında TenantInterceptor ile otomatik atanır.
        var apiKey = ApiKey.Create(
            request.Name, request.Environment, request.Role, generated.Prefix, generated.Hash, request.ExpiresAt);

        db.ApiKeys.Add(apiKey);
        await db.SaveChangesAsync(cancellationToken);

        return new CreateApiKeyResult(
            apiKey.Id, apiKey.Name, apiKey.Prefix, generated.FullKey, apiKey.Role, apiKey.Environment);
    }
}
