namespace RatioMaster.App.ViewModels.Dialogs
{
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;

    /// <summary>Asks for one number (set speed for all). OK waits for the box to have one.</summary>
    public sealed partial class NumberDialogViewModel : DialogViewModel<decimal?>
    {
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(AcceptCommand))]
        private decimal? value;

        public NumberDialogViewModel(string title, string label, decimal initialValue)
        {
            this.Title = title;
            this.Label = label;
            this.value = initialValue;
        }

        public string Label { get; }

        public bool CanAccept => this.Value is not null;

        [RelayCommand(CanExecute = nameof(CanAccept))]
        private void Accept() => this.Close(this.Value);

        [RelayCommand]
        private void Cancel() => this.Close(null);
    }
}
