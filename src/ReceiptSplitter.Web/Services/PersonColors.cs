namespace ReceiptSplitter.Web.Services;

public static class PersonColors
{
    private static readonly string[] Palette =
    [
        "#0d6efd", "#d63384", "#198754", "#fd7e14", "#6f42c1",
        "#20c997", "#dc3545", "#0dcaf0", "#795548", "#6c757d",
    ];

    public static string Get(int index) => Palette[Math.Abs(index) % Palette.Length];
}
