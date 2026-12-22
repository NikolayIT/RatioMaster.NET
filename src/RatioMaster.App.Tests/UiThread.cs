namespace RatioMaster.App.Tests
{
    using Avalonia;
    using Avalonia.Headless;

    /// <summary>
    /// Runs tests on Avalonia's UI thread with the application's styles and resources loaded and no screen: each call gets
    /// an application of its own.
    /// </summary>
    internal static class UiThread
    {
        private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.StartNew(typeof(UiThread));

        /// <summary>Used by the session, which looks for a method of this name.</summary>
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());

        public static Task Run(Action test) => Session.Dispatch(test, TestContext.Current.CancellationToken);

        public static Task Run(Func<Task> test) => Session.Dispatch(
            async () =>
            {
                await test();
                return true;
            },
            TestContext.Current.CancellationToken);
    }
}
