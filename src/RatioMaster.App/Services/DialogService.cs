namespace RatioMaster.App.Services
{
    using System.Collections.Generic;
    using System.Linq;
    using System.Threading.Tasks;

    using Avalonia.Controls;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views;
    using RatioMaster.App.Views.Dialogs;

    public sealed class DialogService(IMainWindowProvider windows) : IDialogService
    {
        public bool CanInterrupt => windows.Window is { } window && IsOnScreen(window) && window.OwnedWindows.Count == 0;

        public async Task<TResult?> ShowAsync<TResult>(DialogViewModel<TResult> viewModel)
        {
            var owner = windows.Window;
            if (owner is null)
            {
                return default;
            }

            // About in the tray menu, for one: a dialog cannot open on a window that is not shown.
            if (!IsOnScreen(owner))
            {
                (owner as MainWindow)?.RestoreFromTray();
            }

            // A dialog that opens while another one is open belongs on top of that.
            owner = owner.OwnedWindows.LastOrDefault(w => w is DialogWindow { IsVisible: true }) ?? owner;

            var window = new DialogWindow { DataContext = viewModel, Title = viewModel.Title };
            window.FitToScreenOf(owner);
            void OnCloseRequested(object? sender, System.EventArgs e) => window.Close();
            viewModel.CloseRequested += OnCloseRequested;
            window.Closed += (_, _) => viewModel.CompleteWithDefault();

            try
            {
                await window.ShowDialog(owner);

                // A dialog that is hidden together with its owner, as when the program is quit, is over without being closed.
                viewModel.CompleteWithDefault();
                return await viewModel.Result;
            }
            finally
            {
                viewModel.CloseRequested -= OnCloseRequested;
            }
        }

        public Task ShowMessageAsync(string title, string message) =>
            this.ShowAsync(new MessageDialogViewModel(title, message, [new DialogButton(Strings.ButtonOk, "ok", IsDefault: true, IsCancel: true)]));

        public async Task<bool> ConfirmAsync(string title, string message, string? okText = null, string? cancelText = null)
        {
            var result = await this.ShowAsync(new MessageDialogViewModel(
                title,
                message,
                [
                    new DialogButton(okText ?? Strings.ButtonOk, "ok", IsDefault: true),
                    new DialogButton(cancelText ?? Strings.ButtonCancel, "cancel", IsCancel: true),
                ]));

            return result == "ok";
        }

        public Task<string?> ChooseAsync(string title, string message, IReadOnlyList<DialogButton> buttons) =>
            this.ShowAsync(new MessageDialogViewModel(title, message, buttons));

        public Task<string?> PromptAsync(string title, string label, string initialValue) =>
            this.ShowAsync(new InputDialogViewModel(title, label, initialValue));

        public Task<decimal?> PromptNumberAsync(string title, string label, decimal initialValue) =>
            this.ShowAsync(new NumberDialogViewModel(title, label, initialValue));

        private static bool IsOnScreen(Window window) =>
            window.IsVisible && window.WindowState != WindowState.Minimized && window is not MainWindow { IsHiding: true };
    }
}
