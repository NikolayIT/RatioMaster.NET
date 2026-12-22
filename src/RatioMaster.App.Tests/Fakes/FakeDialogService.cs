namespace RatioMaster.App.Tests.Fakes
{
    using RatioMaster.App.Services;
    using RatioMaster.App.ViewModels.Dialogs;

    /// <summary>Answers dialogs instead of showing them, and remembers what they said.</summary>
    internal sealed class FakeDialogService : IDialogService
    {
        public bool CanInterrupt { get; set; } = true;

        /// <summary>Gets the dialogs shown, as view models.</summary>
        public List<object> Shown { get; } = [];

        /// <summary>Gets the messages, questions and prompts shown, as "title: text".</summary>
        public List<string> Messages { get; } = [];

        /// <summary>Gets or sets what the user does in a dialog. One that is not closed there is dismissed.</summary>
        public Action<object>? OnShow { get; set; }

        /// <summary>Gets or sets a value indicating whether every yes/no question is answered with yes.</summary>
        public bool Confirm { get; set; } = true;

        /// <summary>Gets or sets the button pressed in every message with several buttons.</summary>
        public string? Choice { get; set; }

        /// <summary>Gets or sets what is typed into every text prompt.</summary>
        public string? Text { get; set; }

        /// <summary>Gets or sets what is typed into every number prompt.</summary>
        public decimal? Number { get; set; }

        /// <summary>Gets the values the prompts started with.</summary>
        public List<object> InitialValues { get; } = [];

        public Task<TResult?> ShowAsync<TResult>(DialogViewModel<TResult> viewModel)
        {
            this.Shown.Add(viewModel);
            this.OnShow?.Invoke(viewModel);
            viewModel.CompleteWithDefault();
            return viewModel.Result;
        }

        public Task ShowMessageAsync(string title, string message)
        {
            this.Messages.Add($"{title}: {message}");
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string title, string message, string? okText = null, string? cancelText = null)
        {
            this.Messages.Add($"{title}: {message}");
            return Task.FromResult(this.Confirm);
        }

        public Task<string?> ChooseAsync(string title, string message, IReadOnlyList<DialogButton> buttons)
        {
            this.Messages.Add($"{title}: {message}");
            return Task.FromResult(this.Choice);
        }

        public Task<string?> PromptAsync(string title, string label, string initialValue)
        {
            this.Messages.Add($"{title}: {label}");
            this.InitialValues.Add(initialValue);
            return Task.FromResult(this.Text);
        }

        public Task<decimal?> PromptNumberAsync(string title, string label, decimal initialValue)
        {
            this.Messages.Add($"{title}: {label}");
            this.InitialValues.Add(initialValue);
            return Task.FromResult(this.Number);
        }
    }
}
