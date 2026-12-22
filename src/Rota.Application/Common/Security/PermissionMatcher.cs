namespace Rota.Application.Common.Security;

/// <summary>
/// Joker (wildcard) izin eşleştirme — Fleetbase'in <c>"{service} {action} {resource}"</c>
/// (burada <c>':'</c> ile) izin modelinin karşılığı. Verilen izin desenleri kümesi, istenen
/// somut izni karşılıyor mu? Desen parçaları <c>'*'</c> ile herhangi bir değere uyar
/// (ör. <c>fleet-ops:*:*</c> tüm fleet-ops eylemlerine, <c>*:*:*</c> her şeye uyar).
/// </summary>
public static class PermissionMatcher
{
    private const char Separator = ':';

    /// <summary>
    /// Verilen izin desenleri kümesi (<paramref name="granted"/>), istenen izni
    /// (<paramref name="required"/> — somut <c>service:action:resource</c>) karşılıyor mu?
    /// </summary>
    public static bool IsGranted(IReadOnlySet<string> granted, string required)
    {
        if (granted.Count == 0 || string.IsNullOrWhiteSpace(required))
            return false;

        // Hızlı yol: birebir eşleşme (küme büyük/küçük harfe duyarsız karşılaştırıcıyla kurulur).
        if (granted.Contains(required))
            return true;

        var req = required.Split(Separator);
        foreach (var pattern in granted)
        {
            if (Matches(pattern, req))
                return true;
        }

        return false;
    }

    private static bool Matches(string pattern, string[] req)
    {
        // Kısa süperadmin gösterimi.
        if (pattern == "*")
            return true;

        var pat = pattern.Split(Separator);
        if (pat.Length != req.Length)
            return false;

        for (var i = 0; i < pat.Length; i++)
        {
            if (pat[i] != "*" && !pat[i].Equals(req[i], StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }
}
