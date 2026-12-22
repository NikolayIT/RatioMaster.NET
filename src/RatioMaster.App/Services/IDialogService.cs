namespace RatioMaster.App.Services
{
    using System.Collections.Generic;
    using System.Threading.Tasks;

    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views.Dialogs;

    /// <summary>Shows dialogs hosted in a shared window; the content view is resolved by the view locator.</summary>
    public interface IDialogService
    {
        /// <summary>
        /// Gets a value indicating whether a dialog the user did not ask for may appear: the window is on the screen and no
        /// other dialog is open.
        /// </summary>
        bool CanInterrupt { get; }

        /// <summary>Shows any dialog view model and returns its result.</summary>
        Task<TResult?> ShowAsync<TResult>(DialogViewModel<TResult> viewModel);

        Task ShowMessageAsync(string title, string message);

        /// <summary>Asks a yes/no question; the buttons default to the translated OK and Cancel.</summary>
        Task<bool> ConfirmAsync(string title, string message, string? okText = null, string? cancelText = null);

        Task<string?> ChooseAsync(string title, string message, IReadOnlyList<DialogButton> buttons);

        Task<string?> PromptAsync(string title, string label, string initialValue);

        /// <summary>Asks for a number that is not negative; null when the user cancelled.</summary>
        Task<decimal?> PromptNumberAsync(string title, string label, decimal initialValue);
    }
}
