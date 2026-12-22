using Rota.Domain.Entities;

namespace Rota.Domain.People;

/// <summary>
/// Personel giderinin hangi maliyet hesabına yazılacağı.
///
/// <para><b>Neden önemli:</b> lojistik firmasının en büyük maliyet kalemi sürücü ve depo
/// ücretidir. Tamamı 770 Genel Yönetim Giderleri'nde toplanınca iki şey birden bozulur:
/// brüt kâr yapay olarak şişer (hizmet maliyeti eksik görünür) ve taşerona yaptırılan iş
/// (740'a giden hakediş) ile öz filoyla yapılan iş yapısal olarak yanlış karşılaştırılır —
/// "kendi aracımız mı ucuz, taşeron mu" sorusunun cevabı sistematik olarak yanlış çıkar.</para>
///
/// <para>Sefer kârlılığı da doğrudan buna bağlı: 740'a girmeyen sürücü ücreti sefer
/// maliyetine hiç yansımaz.</para>
/// </summary>
public static class PayrollCostAllocation
{
    /// <summary>
    /// Departmanın maliyet hesabı.
    ///
    /// <list type="bullet">
    ///   <item><b>740 Hizmet Üretim Maliyeti</b> — operasyon, filo, depo: taşıma
    ///         hizmetini fiilen üreten personel.</item>
    ///   <item><b>760 Pazarlama, Satış ve Dağıtım</b> — satış: geliri getiren ama
    ///         hizmeti üretmeyen personel.</item>
    ///   <item><b>770 Genel Yönetim</b> — muhasebe ve idare: hangi seferle
    ///         ilişkilendirileceği belli olmayan personel.</item>
    /// </list>
    /// </summary>
    public static string AccountFor(Department department) => department switch
    {
        Department.Operations or Department.Fleet or Department.Warehouse
            => ChartOfAccounts.ServiceCost,

        Department.Sales => ChartOfAccounts.MarketingExpenses,

        _ => ChartOfAccounts.AdminExpenses,
    };

    /// <summary>Hesabın insan okunur adı — bordro ekranında maliyet dağılımı gösterilir.</summary>
    public static string AccountLabel(string accountCode) => accountCode switch
    {
        ChartOfAccounts.ServiceCost => "740 Hizmet Üretim Maliyeti",
        ChartOfAccounts.MarketingExpenses => "760 Pazarlama, Satış ve Dağıtım",
        ChartOfAccounts.AdminExpenses => "770 Genel Yönetim Giderleri",
        _ => accountCode,
    };

    /// <summary>Departmanın hizmet üretimine mi yazıldığı — kârlılık raporu bunu kullanır.</summary>
    public static bool IsDirectCost(Department department) =>
        AccountFor(department) == ChartOfAccounts.ServiceCost;
}
