namespace Rota.Api;

/// <summary>
/// Test altyapısının API derlemesini bulmak için kullandığı işaretçi tip.
///
/// <para><b>Neden gerekli:</b> <c>WebApplicationFactory&lt;T&gt;</c> uygulamayı gerçek boru
/// hattıyla ayağa kaldırmak için giriş noktası derlemesinden bir tür görmek zorunda. Üst
/// düzey deyimlerin ürettiği <c>Program</c> sınıfı global ad alanında ve <c>internal</c>;
/// üstelik <c>Rota.AppHost</c> de aynı adı ürettiği için testten referans verildiğinde
/// <c>CS0433</c> ile çakışıyor.</para>
///
/// <para>Ad alanlı bir işaretçi bu iki sorunu birden çözüyor ve <c>Program</c>'ı olduğu gibi
/// bırakıyor. Çalışma zamanında hiçbir şey yapmaz.</para>
/// </summary>
public sealed class ApiEntryPoint;
