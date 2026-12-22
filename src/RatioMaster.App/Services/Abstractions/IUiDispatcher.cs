namespace RatioMaster.App.Services.Abstractions
{
    using System;

    /// <summary>Marshals work onto the UI thread. Replaceable in tests.</summary>
    public interface IUiDispatcher
    {
        void Post(Action action);
    }
}
