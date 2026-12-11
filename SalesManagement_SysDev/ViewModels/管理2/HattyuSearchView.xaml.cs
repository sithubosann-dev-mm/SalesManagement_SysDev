using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Filter = SalesManagement_SysDev.HattyuView.ReceivingFilter;
using State = SalesManagement_SysDev.HattyuView.ReceivingState;
using Row = SalesManagement_SysDev.HattyuView.HattyuDisplayRow;

namespace SalesManagement_SysDev
{
    public partial class HattyuSearchView : UserControl
    {
        private readonly int _loginId;
        private bool _lookupsLoaded;

        public bool IsBusy { get; private set; }
        public event EventHandler? BackRequested;
        public event Func<int, Task<bool>>? DisplayRequested;

        public HattyuSearchView() : this(0) { }

        public HattyuSearchView(int loginEmployeeId)
        {
            InitializeComponent();
            _loginId = loginEmployeeId;
        }

        public bool CanLeave()
        {
            if (!IsBusy) return true;
            MessageBox.Show("処理が終わるまでお待ちください。");
            return false;
        }

        private async void View_Loaded(object sender, RoutedEventArgs e)
        {
            if (DesignerProperties.GetIsInDesignMode(this) || _lookupsLoaded) return;
            await RunAsync(async () =>
            {
                await EnsureLookupsAsync();
                await LoadRowsAsync(new Filter());
            });
        }

        private async Task EnsureLookupsAsync()
        {
            if (_lookupsLoaded) return;
            var lookups = await HattyuView.GetLookupsAsync(_loginId);
            cmbMaker.ItemsSource = lookups.Makers;
            cmbEmployee.ItemsSource = lookups.Employees;
            cmbState.ItemsSource = new List<State>
            {
                new State { Value = null, Name = "すべて" },
                new State { Value = 0, Name = "未入庫" },
                new State { Value = 1, Name = "入庫済" },
                new State { Value = -1, Name = "未設定（旧データ）" }
            };
            cmbState.SelectedIndex = 0;
            _lookupsLoaded = true;
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (IsBusy) return;
            IsBusy = true;
            mainPanel.IsEnabled = false;
            try { await action(); }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(ex);
                MessageBox.Show(HattyuView.ErrorMessage(ex), "発注検索",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                IsBusy = false;
                mainPanel.IsEnabled = true;
            }
        }

        private async Task LoadRowsAsync(Filter filter)
        {
            var rows = await HattyuView.GetHattyusAsync(_loginId, filter);
            gridData.ItemsSource = rows;
            gridData.SelectedIndex = rows.Count > 0 ? 0 : -1;
            if (rows.Count > 0)
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(FocusSelectedResult));
            txtResultCount.Text = rows.Count == 0 ? "該当する伝票がありません。" : $"表示件数：{rows.Count} 明細";
        }

        private async void Search_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async () =>
            {
                await EnsureLookupsAsync();
                await LoadRowsAsync(ReadFilter());
            });
        }

        private async void List_Click(object sender, RoutedEventArgs e)
        {
            await RunAsync(async () =>
            {
                await EnsureLookupsAsync();
                txtId.Clear();
                txtProductId.Clear();
                txtQuantity.Clear();
                cmbMaker.SelectedIndex = -1;
                cmbEmployee.SelectedIndex = -1;
                cmbState.SelectedIndex = 0;
                dpFrom.SelectedDate = dpTo.SelectedDate = null;
                dpFrom.Text = dpTo.Text = "";
                await LoadRowsAsync(new Filter());
            });
        }

        private Filter ReadFilter()
        {
            var f = new Filter
            {
                IdPrefix = txtId.Text.Trim(), ProductIdPrefix = txtProductId.Text.Trim(),
                MakerId = cmbMaker.SelectedValue as int?, EmployeeId = cmbEmployee.SelectedValue as int?,
                Quantity = string.IsNullOrWhiteSpace(txtQuantity.Text) ? null : Filter.Number(txtQuantity.Text, "検索数量", true),
                State = (cmbState.SelectedItem as State)?.Value,
                From = HattyuView.ReadDate(dpFrom, "開始日"), To = HattyuView.ReadDate(dpTo, "終了日")
            };
            f.Validate(); return f;
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (CanLeave()) BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void Data_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            btnDisplay.IsEnabled = gridData.SelectedItem is Row;
        }

        private async void Display_Click(object sender, RoutedEventArgs e)
        {
            if (gridData.SelectedItem is not Row row || DisplayRequested is not { } display) return;
            await RunAsync(async () => { await display(row.HaID); });
        }

        private void FocusSelectedResult()
        {
            if (!IsLoaded || IsBusy || gridData.SelectedItem is not object selectedRow ||
                gridData.Columns.Count == 0)
                return;

            var column = gridData.Columns[0];
            gridData.ScrollIntoView(selectedRow, column);
            gridData.UpdateLayout();
            gridData.CurrentCell = new DataGridCellInfo(selectedRow, column);

            DependencyObject? cellContent = column.GetCellContent(selectedRow);
            while (cellContent != null && cellContent is not DataGridCell)
                cellContent = System.Windows.Media.VisualTreeHelper.GetParent(cellContent);

            if (cellContent is DataGridCell cell)
                Keyboard.Focus(cell);
        }
    }
}
