namespace ElectionsV1.Security;

public static class SouthAfricanIdValidator
{
    public static bool IsValid(string? idNumber)
    {
        if (idNumber is null || idNumber.Length != 13 || idNumber.Any(character => !char.IsAsciiDigit(character)))
        {
            return false;
        }

        var sum = 0;
        var doubleDigit = false;
        for (var index = idNumber.Length - 1; index >= 0; index--)
        {
            var digit = idNumber[index] - '0';
            if (doubleDigit)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }
            sum += digit;
            doubleDigit = !doubleDigit;
        }
        return sum % 10 == 0;
    }
}
