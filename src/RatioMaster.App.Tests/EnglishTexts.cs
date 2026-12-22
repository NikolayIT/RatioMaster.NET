namespace RatioMaster.App.Tests
{
    using System.Globalization;
    using System.Runtime.CompilerServices;

    using AppStrings = RatioMaster.App.Resources.Strings;
    using CoreStrings = RatioMaster.Core.Resources.Strings;

    /// <summary>
    /// The texts follow the UI language of the machine, so on a developer's computer in another language the assertions on
    /// English texts would fail. Tests of the translations set the UI culture themselves.
    /// </summary>
    internal static class EnglishTexts
    {
        [ModuleInitializer]
        internal static void Pin()
        {
            AppStrings.Culture = CultureInfo.InvariantCulture;
            CoreStrings.Culture = CultureInfo.InvariantCulture;
        }
    }
}
