using Foundation;

namespace Rota.Mobile;

/// <summary>
/// iOS sahne temsilcisi. iOS 27'den itibaren UIScene yaşam döngüsü zorunlu; MAUI'nin hazır
/// sahne temsilcisi pencereyi kurmak için yeterli, ek davranış gerekmiyor.
/// </summary>
[Register("SceneDelegate")]
public class SceneDelegate : MauiUISceneDelegate
{
}
