using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

// Simple, elderly-friendly Windows GUI. No console window, no command line.
internal static class GuiApp
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }

    private enum WorkStage { Final, Preview }

    private sealed class ScanArgs
    {
        public WorkStage Stage;
        public ScanSettings Settings;
        public int ExpectedBytes;
    }

    private sealed class ScanResult
    {
        public WorkStage Stage;
        public string Path;
        public string Error;
        public ScanImage Preview;
    }

    private sealed class MainForm : Form
    {
        private readonly BackgroundWorker _worker = new BackgroundWorker();
        private RadioButton _rbDocument;
        private RadioButton _rbPhoto;
        private RadioButton _rbManual;
        private RadioButton _rbMono;
        private RadioButton _rbJpg;
        private RadioButton _rbPdf;
        private RadioButton _rbPng;
        private Label _lblFolder;
        private Label _lblStatus;
        private ProgressBar _bar;
        private Button _btnScan;
        private Button _btnFolder;
        private Button _btnOpen;
        private Button _btnHelp;
        private Button _btnExit;
        private string _outDir;
        private ScanSettings _finalSettings;
        private WorkStage _lastStage;
        private ScanSettings _lastSettings;
        private bool _resetDone;

        public MainForm()
        {
            Text = "Сканирование. Canon MF4018";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.White;
            ClientSize = new Size(920, 720);
            Font = new Font("Segoe UI", 12F);

            _outDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
                "MF4018_Scans");
            try { if (!Directory.Exists(_outDir)) Directory.CreateDirectory(_outDir); }
            catch { }

            BuildUi();

            _worker.WorkerReportsProgress = true;
            _worker.DoWork += Worker_DoWork;
            _worker.ProgressChanged += Worker_ProgressChanged;
            _worker.RunWorkerCompleted += Worker_RunWorkerCompleted;
        }

        private static Font F(float size, bool bold)
        {
            return new Font("Segoe UI", size,
                bold ? FontStyle.Bold : FontStyle.Regular);
        }

        private void BuildUi()
        {
            Label header = new Label();
            header.Text = "Сканирование на Canon MF4018";
            header.Location = new Point(24, 16);
            header.Size = new Size(872, 44);
            header.Font = F(20F, true);
            header.ForeColor = Color.FromArgb(30, 60, 90);
            Controls.Add(header);

            Label hint = new Label();
            hint.Text = "Положите лист на стекло МФУ и закройте крышку. Потом нажмите зелёную кнопку.";
            hint.Location = new Point(24, 64);
            hint.Size = new Size(872, 36);
            hint.Font = F(13F, false);
            hint.ForeColor = Color.FromArgb(70, 70, 70);
            Controls.Add(hint);

            GroupBox gbWhat = new GroupBox();
            gbWhat.Text = "Что сканируем?";
            gbWhat.Location = new Point(24, 112);
            gbWhat.Size = new Size(872, 190);
            gbWhat.Font = F(12F, true);
            Controls.Add(gbWhat);

            _rbDocument = new RadioButton();
            _rbDocument.Text = "Обычный документ";
            _rbDocument.Location = new Point(24, 28);
            _rbDocument.Size = new Size(820, 34);
            _rbDocument.Font = F(14F, false);
            _rbDocument.Checked = true;
            gbWhat.Controls.Add(_rbDocument);

            _rbPhoto = new RadioButton();
            _rbPhoto.Text = "Старая фотография (убрать белые поля)";
            _rbPhoto.Location = new Point(24, 70);
            _rbPhoto.Size = new Size(820, 34);
            _rbPhoto.Font = F(14F, false);
            gbWhat.Controls.Add(_rbPhoto);

            _rbManual = new RadioButton();
            _rbManual.Text = "Выбрать часть листа (сначала предпросмотр)";
            _rbManual.Location = new Point(24, 112);
            _rbManual.Size = new Size(820, 34);
            _rbManual.Font = F(14F, false);
            gbWhat.Controls.Add(_rbManual);

            _rbMono = new RadioButton();
            _rbMono.Text = "Чёрно-белый документ";
            _rbMono.Location = new Point(24, 154);
            _rbMono.Size = new Size(820, 34);
            _rbMono.Font = F(14F, false);
            gbWhat.Controls.Add(_rbMono);

            GroupBox gbFormat = new GroupBox();
            gbFormat.Text = "Формат файла";
            gbFormat.Location = new Point(24, 312);
            gbFormat.Size = new Size(872, 72);
            gbFormat.Font = F(12F, true);
            Controls.Add(gbFormat);

            _rbJpg = new RadioButton();
            _rbJpg.Text = "JPG — для фото (рекомендуется)";
            _rbJpg.Location = new Point(24, 24);
            _rbJpg.Size = new Size(260, 36);
            _rbJpg.Font = F(12F, false);
            _rbJpg.Checked = true;
            gbFormat.Controls.Add(_rbJpg);

            _rbPdf = new RadioButton();
            _rbPdf.Text = "PDF — для документов";
            _rbPdf.Location = new Point(306, 24);
            _rbPdf.Size = new Size(250, 36);
            _rbPdf.Font = F(12F, false);
            gbFormat.Controls.Add(_rbPdf);

            _rbPng = new RadioButton();
            _rbPng.Text = "PNG — без потерь";
            _rbPng.Location = new Point(578, 24);
            _rbPng.Size = new Size(270, 36);
            _rbPng.Font = F(12F, false);
            gbFormat.Controls.Add(_rbPng);

            GroupBox gbWhere = new GroupBox();
            gbWhere.Text = "Куда сохранить?";
            gbWhere.Location = new Point(24, 396);
            gbWhere.Size = new Size(872, 86);
            gbWhere.Font = F(12F, true);
            Controls.Add(gbWhere);

            Label folderTitle = new Label();
            folderTitle.Text = "Файл появится здесь:";
            folderTitle.Location = new Point(18, 18);
            folderTitle.Size = new Size(300, 24);
            folderTitle.Font = F(11F, false);
            gbWhere.Controls.Add(folderTitle);

            _lblFolder = new Label();
            _lblFolder.Text = _outDir;
            _lblFolder.Location = new Point(18, 42);
            _lblFolder.Size = new Size(650, 28);
            _lblFolder.Font = F(12F, false);
            _lblFolder.ForeColor = Color.FromArgb(40, 90, 150);
            gbWhere.Controls.Add(_lblFolder);

            _btnFolder = new Button();
            _btnFolder.Text = "Выбрать другую папку";
            _btnFolder.Location = new Point(690, 24);
            _btnFolder.Size = new Size(160, 40);
            _btnFolder.Font = F(11F, false);
            _btnFolder.Click += BtnFolder_Click;
            gbWhere.Controls.Add(_btnFolder);

            _btnScan = new Button();
            _btnScan.Text = "СКАНИРОВАТЬ";
            _btnScan.Location = new Point(24, 498);
            _btnScan.Size = new Size(872, 62);
            _btnScan.Font = F(18F, true);
            _btnScan.BackColor = Color.FromArgb(39, 174, 96);
            _btnScan.ForeColor = Color.White;
            _btnScan.FlatStyle = FlatStyle.Flat;
            _btnScan.FlatAppearance.BorderSize = 0;
            _btnScan.Cursor = Cursors.Hand;
            _btnScan.Click += BtnScan_Click;
            Controls.Add(_btnScan);
            AcceptButton = _btnScan;

            _bar = new ProgressBar();
            _bar.Location = new Point(24, 576);
            _bar.Size = new Size(872, 22);
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            _bar.Value = 0;
            Controls.Add(_bar);

            _lblStatus = new Label();
            _lblStatus.Text = "Всё готово. Нажмите зелёную кнопку, когда лист лежит на стекле.";
            _lblStatus.Location = new Point(24, 608);
            _lblStatus.Size = new Size(872, 36);
            _lblStatus.Font = F(13F, false);
            _lblStatus.ForeColor = Color.FromArgb(60, 60, 60);
            Controls.Add(_lblStatus);

            _btnOpen = new Button();
            _btnOpen.Text = "Открыть папку с файлами";
            _btnOpen.Location = new Point(24, 656);
            _btnOpen.Size = new Size(300, 42);
            _btnOpen.Font = F(12F, false);
            _btnOpen.Click += BtnOpen_Click;
            Controls.Add(_btnOpen);

            _btnHelp = new Button();
            _btnHelp.Text = "Что делать, если не работает?";
            _btnHelp.Location = new Point(340, 656);
            _btnHelp.Size = new Size(250, 42);
            _btnHelp.Font = F(12F, false);
            _btnHelp.Click += BtnHelp_Click;
            Controls.Add(_btnHelp);

            _btnExit = new Button();
            _btnExit.Text = "Выйти";
            _btnExit.Location = new Point(606, 656);
            _btnExit.Size = new Size(290, 42);
            _btnExit.Font = F(12F, false);
            _btnExit.Click += BtnExit_Click;
            Controls.Add(_btnExit);
            CancelButton = _btnExit;
        }

        private void BtnFolder_Click(object sender, EventArgs e)
        {
            FolderBrowserDialog d = new FolderBrowserDialog();
            d.Description = "Выберите папку, куда сохранять сканы";
            d.SelectedPath = _outDir;
            d.ShowNewFolderButton = true;
            if (d.ShowDialog(this) == DialogResult.OK)
            {
                _outDir = d.SelectedPath;
                _lblFolder.Text = _outDir;
            }
        }

        private void BtnOpen_Click(object sender, EventArgs e)
        {
            OpenFolder();
        }

        private void BtnHelp_Click(object sender, EventArgs e)
        {
            ShowAlert(
                "1. Включите МФУ.\n" +
                "2. Положите лист на стекло и закройте крышку.\n" +
                "3. Нажмите зелёную кнопку «СКАНИРОВАТЬ».\n" +
                "4. Дождитесь сообщения «Готово».\n\n" +
                "Если выбрали «Выбрать часть листа»:\n" +
                "сначала появится предпросмотр. Обведите нужный кусочек\n" +
                "и нажмите «Сканировать выбранное».\n\n" +
                "Если сканер не отвечает:\n" +
                "1. Выключите и снова включите МФУ кнопкой питания.\n" +
                "2. Проверьте, что на стекле нет карточки, мешающей каретке.\n" +
                "3. Закройте крышку и нажмите кнопку ещё раз.\n\n" +
                "Программа также предложит перезапустить только сканер —\n" +
                "компьютер перезагружать и USB вытаскивать не нужно.",
                "Подсказка",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private void BtnExit_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void BtnScan_Click(object sender, EventArgs e)
        {
            if (_worker.IsBusy) return;
            _resetDone = false;

            ScanSettings s = MakeSettings();
            _finalSettings = s;

            if (_rbManual.Checked)
            {
                ScanSettings preview = new ScanSettings();
                // 150 dpi is already proven on this device and is still fast.
                // Avoid experimental 75 dpi, which can leave the scanner busy.
                preview.Dpi = 150; // proven safe on MF4010
                preview.Color = true;
                preview.OutputDir = s.OutputDir;
                preview.BaseName = s.BaseName + "_preview";
                StartWork(WorkStage.Preview, preview, "Делаем быстрый предпросмотр...");
            }
            else
            {
                StartWork(WorkStage.Final, s,
                    "Идёт сканирование. Не открывайте крышку и не трогайте МФУ...");
            }
        }

        private ScanSettings MakeSettings()
        {
            ScanSettings s = new ScanSettings();
            s.Dpi = 300;
            s.OutputDir = _outDir;
            s.BaseName = "scan_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            s.Format = SelectedFormat();

            if (_rbPhoto.Checked)
            {
                s.Color = true;
                s.BlackWhite = false;
                s.AutoCrop = true;
            }
            else if (_rbManual.Checked)
            {
                s.Color = true;
                s.BlackWhite = false;
            }
            else if (_rbMono.Checked)
            {
                s.Color = false;
                s.BlackWhite = true;
            }
            else
            {
                s.Color = true;
                s.BlackWhite = false;
            }
            return s;
        }

        private string SelectedFormat()
        {
            if (_rbPdf != null && _rbPdf.Checked) return "pdf";
            if (_rbPng != null && _rbPng.Checked) return "png";
            return "jpg";
        }

        private void StartWork(WorkStage stage, ScanSettings settings, string status)
        {
            _lastStage = stage;
            _lastSettings = settings;
            ScanArgs args = new ScanArgs();
            args.Stage = stage;
            args.Settings = settings;
            args.ExpectedBytes = ExpectedBytes(settings);
            SetBusy(true);
            _bar.Value = 0;
            _lblStatus.Text = status;
            _worker.RunWorkerAsync(args);
        }

        private static int ExpectedBytes(ScanSettings s)
        {
            int w = (640 * s.Dpi) / 75;
            int h = (877 * s.Dpi) / 75;
            int raw = ((w + 31) / 32) * 32;
            int channels = s.Color ? 3 : 1;
            long total = (long)raw * channels * h;
            return total > int.MaxValue ? int.MaxValue : (int)total;
        }

        private void SetBusy(bool busy)
        {
            _btnScan.Enabled = !busy;
            _btnFolder.Enabled = !busy;
            _rbDocument.Enabled = !busy;
            _rbPhoto.Enabled = !busy;
            _rbManual.Enabled = !busy;
            _rbMono.Enabled = !busy;
            if (_rbJpg != null) _rbJpg.Enabled = !busy;
            if (_rbPdf != null) _rbPdf.Enabled = !busy;
            if (_rbPng != null) _rbPng.Enabled = !busy;
            _btnScan.Text = busy ? "СКАНИРУЕМ..." : "СКАНИРОВАТЬ";
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // Messages must be visible even when a browser or terminal window is
        // covering the scanner window — otherwise it looks like a freeze.
        private void ShowAlert(string message, string title, MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            TopMost = true;
            Activate();
            BringToFront();
            try
            {
                MessageBox.Show(this, message, title, buttons, icon);
            }
            finally
            {
                TopMost = false;
            }
        }

        private void Worker_DoWork(object sender, DoWorkEventArgs e)
        {
            ScanArgs args = (ScanArgs)e.Argument;
            BackgroundWorker w = (BackgroundWorker)sender;
            Action<int> report = delegate(int bytes)
            {
                int pct = args.ExpectedBytes <= 0
                    ? 0
                    : (int)((long)bytes * 100 / args.ExpectedBytes);
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                w.ReportProgress(pct);
            };

            try
            {
                if (args.Stage == WorkStage.Preview)
                {
                    ScanImage img = ScanJob.Capture(args.Settings, report);
                    e.Result = new ScanResult { Stage = WorkStage.Preview, Preview = img };
                }
                else
                {
                    string path = ScanJob.Run(args.Settings, report);
                    e.Result = new ScanResult { Stage = WorkStage.Final, Path = path };
                }
            }
            catch (Exception ex)
            {
                e.Result = new ScanResult
                {
                    Stage = args.Stage,
                    Error = FriendlyError(ex)
                };
            }
        }

        private void Worker_ProgressChanged(object sender, ProgressChangedEventArgs e)
        {
            _bar.Value = e.ProgressPercentage;
            string what = _lblStatus.Text.StartsWith("Делаем") ? "предпросмотр" : "сканирование";
            _lblStatus.Text = "Идёт " + what + "... " + e.ProgressPercentage + "%";
        }

        private void Worker_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            SetBusy(false);
            ScanResult r = e.Result as ScanResult;
            if (r == null || !string.IsNullOrEmpty(r.Error))
            {
                _bar.Value = 0;
                string msg = r == null ? "Неизвестная ошибка." : r.Error;
                _lblStatus.Text = "Не получилось. Прочитайте сообщение на экране.";

                if (!_resetDone && IsStuckError(msg) && AskForUsbReset())
                {
                    if (RunUsbReset())
                    {
                        _resetDone = true;
                        StartWork(_lastStage, _lastSettings,
                            "Сканер перезапущен. Повторяем сканирование...");
                        return;
                    }
                    ShowAlert("Не удалось перезапустить сканер. Возможно, запрос Windows был отменён.\n\n" + msg,
                        "Не получилось сканировать", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                ShowAlert(msg, "Не получилось сканировать",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (r.Stage == WorkStage.Preview)
            {
                using (CropForm form = new CropForm(r.Preview))
                {
                    if (form.ShowDialog(this) != DialogResult.OK)
                    {
                        _bar.Value = 0;
                        _lblStatus.Text = "Отменено. Нажмите зелёную кнопку, чтобы попробовать снова.";
                        return;
                    }

                    Rectangle crop = form.UseWholePage ? Rectangle.Empty : form.SelectedRect;
                    if (!crop.IsEmpty && r.Preview != null)
                    {
                        int fullW = (640 * _finalSettings.Dpi) / 75;
                        int fullH = (877 * _finalSettings.Dpi) / 75;
                        double sx = (double)fullW / r.Preview.Width;
                        double sy = (double)fullH / r.Preview.Height;
                        crop = new Rectangle(
                            (int)Math.Round(crop.X * sx),
                            (int)Math.Round(crop.Y * sy),
                            Math.Max(1, (int)Math.Round(crop.Width * sx)),
                            Math.Max(1, (int)Math.Round(crop.Height * sy)));
                    }
                    _finalSettings.Crop = crop;
                    StartWork(WorkStage.Final, _finalSettings,
                        "Идёт сканирование выбранного кусочка...");
                }
                return;
            }

            _bar.Value = 100;
            _lblStatus.Text = "Готово! Файл сохранён: " + r.Path;
            ShowAlert(
                "Готово!\n\nФайл сохранён:\n" + r.Path +
                "\n\nПапка с файлом откроется автоматически.",
                "Сканирование завершено",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            OpenFolder();
        }

        private static bool IsStuckError(string msg)
        {
            return !string.IsNullOrEmpty(msg) &&
                (msg.Contains("Сканер не отвечает") ||
                 msg.Contains("query_status") ||
                 msg.Contains("995") ||
                 msg.Contains("WriteFile") ||
                 msg.Contains("нет ответа"));
        }

        private DialogResult Alert(string message, string title,
            MessageBoxButtons buttons, MessageBoxIcon icon)
        {
            TopMost = true;
            Activate();
            BringToFront();
            try { return MessageBox.Show(this, message, title, buttons, icon); }
            finally { TopMost = false; }
        }

        private bool AskForUsbReset()
        {
            return Alert(
                "Сканер застыл и не отвечает.\n\n" +
                "Можно перезапустить только сканер — другие программы (фотошоп и т.д.) " +
                "останутся открытыми, компьютер перезагружать не нужно.\n" +
                "Появится запрос Windows — нажмите «Да».\n\n" +
                "Перезапустить сканер?",
                "Сканер не отвечает",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        private bool RunUsbReset()
        {
            try
            {
                string helper = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "_service", "UsbResetHelper.exe");
                if (!File.Exists(helper)) return false;

                ProcessStartInfo psi = new ProcessStartInfo(helper);
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                psi.WindowStyle = ProcessWindowStyle.Normal;
                Process p = Process.Start(psi);
                if (p == null) return false;
                if (!p.WaitForExit(60000)) return false;

                string log = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "_service", "usb_reset_log.txt");
                if (!File.Exists(log)) return false;
                string text = File.ReadAllText(log);
                return text.Contains("Включение сканера: CR=00000000") ||
                       text.Contains("Включение сканера: CR=0");
            }
            catch { return false; }
        }

        private static string FriendlyError(Exception ex)
        {
            string m = ex == null ? "" : ex.Message;
            if (m.Contains("995") || m.Contains("WriteFile") ||
                m.Contains("нет ответа") || m.Contains("query_status") ||
                m.Contains("not responding"))
            {
                return "Сканер не отвечает.\n\n" +
                       "1. Выключите и снова включите МФУ кнопкой питания.\n" +
                       "2. Проверьте стекло, закройте крышку и нажмите зелёную кнопку снова.\n\n" +
                       "Другие программы (например, фотошоп) закрывать не нужно.";
            }
            if (m.Contains("0x1414"))
            {
                return "МФУ ещё занято — каретка возвращается в исходное положение.\n" +
                       "Подождите 10 секунд и нажмите кнопку ещё раз.";
            }
            if (m.Contains("0x1515"))
            {
                return "Сканирование было отменено устройством.\n" +
                       "Проверьте, нет ли листа в АПД, и попробуйте ещё раз.";
            }
            return "Не удалось сканировать.\n\n" + m +
                   "\n\nЕсли сканер не отвечает, проверьте стекло и попробуйте ещё раз.";
        }

        private void OpenFolder()
        {
            try
            {
                if (Directory.Exists(_outDir))
                    Process.Start("explorer.exe", "\"" + _outDir + "\"");
                else
                    ShowAlert( "Папка ещё не создана. Сначала сканируйте.",
                        "Папка не найдена", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                ShowAlert( "Не удалось открыть папку:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
