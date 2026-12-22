namespace Peritum.Protect.Core.Files;

/// <summary>Office Open XML files, with and without macros. The one list every check and copy uses.</summary>
internal static class OfficeFiles
{
    public static bool IsWord(string extension) => Is(extension, ".docx", ".docm");
    public static bool IsExcel(string extension) => Is(extension, ".xlsx", ".xlsm");
    public static bool IsPowerPoint(string extension) => Is(extension, ".pptx", ".pptm");
    public static bool IsOffice(string extension) => IsWord(extension) || IsExcel(extension) || IsPowerPoint(extension);

    private static bool Is(string extension, string plain, string macros) =>
        extension.Equals(plain, StringComparison.OrdinalIgnoreCase) ||
        extension.Equals(macros, StringComparison.OrdinalIgnoreCase);
}
