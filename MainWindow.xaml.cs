using System.Collections.Specialized;
using System.Windows;
using Safety_MotorControl.ViewModels;

namespace Safety_MotorControl
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            if (DataContext is MainViewModel vm)
                vm.LogMessages.CollectionChanged += LogMessages_CollectionChanged;
        }

        private void LogMessages_CollectionChanged(object? sender,
            NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Add && LogListBox.Items.Count > 0)
                LogListBox.ScrollIntoView(LogListBox.Items[^1]);
        }

        private void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
        {
            if (DataContext is MainViewModel vm) vm.Dispose();
        }
    }
}