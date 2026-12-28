namespace DoableStack.Poc;

internal static class Compiled
{
    /// <summary>Compiled programs have no assembly files. Do not ask RuntimeFeature.IsDynamicCodeSupported: PublishAot in
    /// the project turns that off for ordinary runs too.</summary>
    public static bool IsNativeAot => typeof(object).Assembly.Location.Length == 0;
}
