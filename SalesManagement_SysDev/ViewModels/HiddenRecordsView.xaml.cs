using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev
{
    public partial class HiddenRecordsView : UserControl
    {
        private void SavePdf_Click(object sender, RoutedEventArgs e)
        {
            if (IsBusy) return;
            PdfReportExporter.Save(this, "非表示一覧", $"非表示一覧_{DateTime.Now:yyyyMMdd}.pdf", recordsGrid);
        }

        private const string AllCategories = "全種別";
        private readonly int _employeeId;
        private string _role = "";
        private bool _loaded;

        public HiddenRecordsView(int employeeId)
        {
            InitializeComponent();
            _employeeId = employeeId;
        }

        public bool IsBusy { get; private set; }

        private async void View_Loaded(object sender, RoutedEventArgs e)
        {
            if (_loaded) return;
            _loaded = true;
            await RunAsync(SearchAsync);
        }

        private async void Search_Click(object sender, RoutedEventArgs e) => await RunAsync(SearchAsync);

        private async void List_Click(object sender, RoutedEventArgs e)
        {
            categoryFilter.SelectedIndex = 0;
            idFilter.Clear();
            await RunAsync(SearchAsync);
        }

        private async Task SearchAsync()
        {
            int? id = null;
            if (!string.IsNullOrWhiteSpace(idFilter.Text))
            {
                if (!int.TryParse(idFilter.Text, out int value) || value <= 0)
                    throw new InvalidOperationException("IDは正の整数で入力してください。");
                id = value;
            }

            string category = categoryFilter.SelectedItem as string ?? AllCategories;
            recordsGrid.ItemsSource = null;
            var result = await HiddenRecordService.SearchAsync(
                _employeeId, category == AllCategories ? null : category, id);

            if (_role != result.Role)
            {
                _role = result.Role;
                categoryFilter.Items.Clear();
                categoryFilter.Items.Add(AllCategories);
                foreach (string item in HiddenRecordService.AllowedCategories(_role))
                    categoryFilter.Items.Add(item);
                categoryFilter.SelectedItem = categoryFilter.Items.Contains(category) ? category : AllCategories;
                deleteButton.Visibility = _role == "管理者" ? Visibility.Visible : Visibility.Collapsed;
            }

            recordsGrid.ItemsSource = result.Records;
            statusText.Text = $"表示件数：{result.Records.Count}件";
        }

        private void Records_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateActions();

        private void UpdateActions()
        {
            bool canChange = !IsBusy && recordsGrid.SelectedItem is HiddenRecord record &&
                HiddenRecordService.CanAccess(_role, record.Category);
            restoreButton.IsEnabled = canChange;
            deleteButton.IsEnabled = canChange && _role == "管理者";
        }

        private async void Restore_Click(object sender, RoutedEventArgs e) => await ChangeVisibilityAsync(delete: false);
        private async void Delete_Click(object sender, RoutedEventArgs e) => await ChangeVisibilityAsync(delete: true);

        private async Task ChangeVisibilityAsync(bool delete)
        {
            if (IsBusy || recordsGrid.SelectedItem is not HiddenRecord selected) return;

            string action = delete ? "削除" : "表示に戻す";
            string note = delete ? "\n論理削除として記録します。この画面からは元に戻せません。" : "";
            if (MessageBox.Show($"{selected.Category} ID：{selected.Id} に「{action}」を実行しますか？{note}",
                action, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            await RunAsync(async () =>
            {
                try
                {
                    await HiddenRecordService.ChangeVisibilityAsync(_employeeId, selected, delete);
                }
                finally
                {
                    recordsGrid.ItemsSource = null;
                }

                try
                {
                    await SearchAsync();
                    statusText.Text = $"{action}を実行しました。{statusText.Text}";
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                    statusText.Text = $"{action}を実行しました。一覧の更新に失敗したため、検索し直してください。";
                }
            });
        }

        private async Task RunAsync(Func<Task> action)
        {
            if (IsBusy) return;
            IsBusy = true;
            mainPanel.IsEnabled = false;
            try
            {
                await action();
            }
            catch (InvalidOperationException ex)
            {
                statusText.Text = ex.Message;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                statusText.Text = "処理できませんでした。時間をおいて再度お試しください。";
            }
            finally
            {
                IsBusy = false;
                mainPanel.IsEnabled = true;
                UpdateActions();
            }
        }
    }
}
