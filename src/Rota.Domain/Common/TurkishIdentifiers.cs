namespace Rota.Domain.Common;

/// <summary>
/// Türkiye'ye özgü kimlik numarası doğrulayıcıları: TCKN (T.C. Kimlik No, 11 hane) ve
/// VKN (Vergi Kimlik No, 10 hane). Yalnızca algoritmik/format geçerliliğini kontrol eder;
/// numaranın gerçekte tahsis edilip edilmediğini doğrulamaz (o resmi servis gerektirir).
/// </summary>
public static class TurkishIdentifiers
{
    /// <summary>T.C. Kimlik Numarasının (11 hane) algoritmik geçerliliğini kontrol eder.</summary>
    public static bool IsValidTckn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 11 || !value.All(char.IsDigit))
            return false;

        var d = value.Select(c => c - '0').ToArray();
        if (d[0] == 0) return false;

        var oddSum = d[0] + d[2] + d[4] + d[6] + d[8];      // 1., 3., 5., 7., 9.
        var evenSum = d[1] + d[3] + d[5] + d[7];             // 2., 4., 6., 8.

        var tenth = ((oddSum * 7) - evenSum) % 10;
        if (tenth < 0) tenth += 10;
        if (tenth != d[9]) return false;

        var eleventh = (oddSum + evenSum + d[9]) % 10;
        return eleventh == d[10];
    }

    /// <summary>Vergi Kimlik Numarasının (10 hane) algoritmik geçerliliğini kontrol eder.</summary>
    public static bool IsValidVkn(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length != 10 || !value.All(char.IsDigit))
            return false;

        var d = value.Select(c => c - '0').ToArray();
        long sum = 0;

        for (var i = 0; i < 9; i++)
        {
            var tmp = (d[i] + (9 - i)) % 10;
            if (tmp != 0)
            {
                tmp = (tmp * (1 << (9 - i))) % 9;
                if (tmp == 0) tmp = 9;
            }
            sum += tmp;
        }

        var check = (10 - (sum % 10)) % 10;
        return check == d[9];
    }
}
