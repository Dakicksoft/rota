using Microsoft.Maui.Handlers;

namespace Rota.Mobile.Controls;

/// <summary>
/// Metin alanlarının native kaplamasını kaldırır.
///
/// <para><b>Sorun:</b> uygulamada alanın görünümünü saran <see cref="Border"/> çiziyor —
/// <c>NativeField</c> ve <c>FieldFrame</c> stilleri dolguyu, köşe yarıçapını ve kenarlığı
/// veriyor. Ama native kontrol bunu bilmiyor ve kendi kaplamasını da çiziyor: iOS'ta
/// <c>UITextField</c>'in yuvarlak kenarlığı, Android'de <c>EditText</c>'in Material alt
/// çizgisi. Sonuç, giriş ekranında görülen şey — kutunun içinde ikinci bir ince çizgi.</para>
///
/// <para><b>Çözüm:</b> native kontrol görsel olarak hiçbir şey katmıyor. Dolgu, köşe ve
/// kenarlık tek yerden, XAML'deki stilden geliyor; platform yalnızca metni ve imleci
/// çiziyor.</para>
///
/// <para><b>Neden iki platform aynı dosyada:</b> bu bir tasarım eşitliği sorunu ve ayrı
/// dosyalara bölündüğünde biri güncellenip diğeri unutuluyor — Raf'ta yalnızca Android
/// tarafı yazılmıştı ve iOS'un kendi çizgisi yıllarca öyle kaldı. Yan yana duran iki dal,
/// birinin eksikliğini görünür kılıyor.</para>
///
/// <para>Kayıt <see cref="MauiProgram"/> içinde, uygulama kurulurken bir kez yapılıyor.
/// <c>AppendToMapping</c> haritanın sonuna ekliyor: MAUI kendi işini bitirdikten sonra
/// çalışıyor, yani düzelttiğimiz şeyin üstüne yazılmıyor.</para>
/// </summary>
internal static class FieldLook
{
    private const string Key = nameof(FieldLook);

    public static void Apply()
    {
        EntryHandler.Mapper.AppendToMapping(Key, (handler, _) => Flatten(handler.PlatformView));
        EditorHandler.Mapper.AppendToMapping(Key, (handler, _) => Flatten(handler.PlatformView));
        SearchBarHandler.Mapper.AppendToMapping(Key, (handler, _) => Flatten(handler.PlatformView));
    }

#if IOS

    /// <summary>Tek satırlık alan — <c>Entry</c> ve <c>SearchBar</c>.</summary>
    private static void Flatten(UIKit.UIView platform)
    {
        // SearchBar'ın kendisi bir konteyner; içindeki metin alanı aranıyor.
        var field = platform as UIKit.UITextField
                    ?? (platform as UIKit.UISearchBar)?.ValueForKey(
                        new Foundation.NSString("searchField")) as UIKit.UITextField;

        if (field is not null)
        {
            // Asıl suçlu: varsayılan RoundedRect kenarlığı, Border'ımızın içinde ikinci bir
            // yuvarlak dikdörtgen olarak beliriyor.
            field.BorderStyle = UIKit.UITextBorderStyle.None;
            field.BackgroundColor = UIKit.UIColor.Clear;
            field.Layer.BorderWidth = 0;
            field.Layer.BackgroundColor = UIKit.UIColor.Clear.CGColor;
        }

        if (platform is UIKit.UISearchBar search)
        {
            search.BackgroundImage = new UIKit.UIImage();
            search.BackgroundColor = UIKit.UIColor.Clear;
        }
        else if (platform is UIKit.UITextView text)
        {
            FlattenTextView(text);
        }
    }

    /// <summary>Çok satırlı alan — <c>Editor</c>.</summary>
    private static void FlattenTextView(UIKit.UITextView view)
    {
        view.BackgroundColor = UIKit.UIColor.Clear;
        view.Layer.BorderWidth = 0;

        // UITextView metni kendi iç boşluğuyla içeri itiyor. Yatay hizası bu yüzden aynı
        // karttaki etiketlerle tutmuyordu; boşluk Border'dan gelmeli, kontrolden değil.
        view.TextContainerInset = new UIKit.UIEdgeInsets(8, 0, 8, 0);
        view.TextContainer.LineFragmentPadding = 0;
    }

#elif ANDROID

    private static void Flatten(global::Android.Views.View platform)
    {
        if (platform is not global::Android.Widget.EditText text)
        {
            return;
        }

        // Material alt çizgisi arka plan çizilebilirinden geliyor; tint'i saydamlaştırmak
        // yetmiyor, çizilebilirin kendisi kaldırılıyor. Dolguyu zaten Border veriyor.
        text.Background = null;

        // Yatay iç boşluk da Border'ın işi. EditText'in kendi boşluğu üstüne binince metin,
        // aynı karttaki etiketlerden birkaç piksel içeride başlıyordu.
        text.SetPadding(0, text.PaddingTop, 0, text.PaddingBottom);

        // Alt çizgi gittiğinde onun bıraktığı boşluk kalıyor ve metin yukarıda asılı duruyor.
        // Tek satırlık alanda dikey ortalama bunu düzeltiyor; çok satırlıda metin yukarıdan
        // başlamalı, ortalamak ikinci satır gelene kadar tuhaf görünürdü.
        text.Gravity = text.MaxLines > 1
            ? global::Android.Views.GravityFlags.Top | global::Android.Views.GravityFlags.Start
            : global::Android.Views.GravityFlags.CenterVertical | global::Android.Views.GravityFlags.Start;
    }

#else

    private static void Flatten(object platform)
    {
        // Windows ve MacCatalyst: sürücü uygulaması oralara gönderilmiyor, kaplama olduğu gibi
        // kalıyor. Boş bırakmak, denenmemiş bir düzeltmeyi yayınlamaktan iyi.
    }

#endif
}
