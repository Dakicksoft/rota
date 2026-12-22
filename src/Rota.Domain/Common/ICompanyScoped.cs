namespace Rota.Domain.Common;

/// <summary>
/// Çok-kiracılı (multi-tenant) entity işaretleyicisi. Bu arayüzü uygulayan her entity,
/// verinin ait olduğu <see cref="CompanyId"/> (tenant) ile izole edilir:
/// <list type="bullet">
///   <item>Yazma: kayıt eklenirken CompanyId otomatik atanır (TenantInterceptor).</item>
///   <item>Okuma: EF global query filter yalnızca aktif şirketin kayıtlarını döner.</item>
/// </list>
/// Fleetbase'deki <c>company_uuid</c> + <c>CompanyScope</c> mekanizmasının karşılığıdır.
/// </summary>
public interface ICompanyScoped
{
    Guid CompanyId { get; set; }
}
