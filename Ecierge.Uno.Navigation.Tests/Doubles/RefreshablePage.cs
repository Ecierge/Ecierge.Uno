namespace Ecierge.Uno.Navigation.Tests.Doubles;

using System.Windows.Input;

/// <summary>
/// Stands for a page that loads its data again when it is asked to, and counts how often it was.
/// </summary>
internal sealed class RefreshablePage(bool canExecute = true) : IRefreshable
{
    internal sealed class CountingCommand(bool canExecute) : ICommand
    {
        public int Executions { get; private set; }

        public event EventHandler? CanExecuteChanged { add { } remove { } }

        public bool CanExecute(object? parameter) => canExecute;

        public void Execute(object? parameter) => Executions++;
    }

    public CountingCommand Command { get; } = new(canExecute);

    public ICommand RefreshCommand => Command;
}
