using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Simple, elderly-friendly Windows GUI. No console window, no command line.
// DPI-aware: all positions/sizes are scaled from 96-DPI design units, fonts are
// in points and scale automatically, so 125/150/175% Windows scaling stays sharp.
internal static class GuiApp
{
    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }

    private enum WorkStage { Final, Preview, Setup }

    private sealed class ScanArgs
    {
        public WorkStage Stage;
        public ScanSettings Settings;
        public int ExpectedBytes;
        public ScannerModel Model;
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
        private float _uiScale = 1f;
        private ScannerModel _detectedModel;

        [DllImport("user32.dll")]
        private static extern uint GetDpiForSystem();

        public MainForm()
        {
            AutoScaleMode = AutoScaleMode.None;
            try { _uiScale = GetDpiForSystem() / 96f; }
            catch
            {
                try
                {
                    using (Graphics g = Graphics.FromHwnd(IntPtr.Zero))
                        _uiScale = g.DpiX / 96f;
                }
                catch { _uiScale = 1f; }
            }
            if (_uiScale < 1f) _uiScale = 1f;
            if (_uiScale > 4f) _uiScale = 4f;

            try
            {
                ScannerUsbDevice dev = ScannerDevice.Find();
                if (dev != null) _detectedModel = ScannerModel.Find(dev.Pid);
            }
            catch { }

            Text = "Сканирование. " + ModelTitle();
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.White;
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

            FitToScreen();
        }

        private string ModelTitle()
        {
            return _detectedModel != null ? _detectedModel.DisplayName : "Canon imageCLASS";
        }

        private int S(int value)
        {
            return (int)Math.Round(value * _uiScale);
        }

        private void Place(Control c, int x, int y, int w, int h)
        {
            c.Location = new Point(S(x), S(y));
            c.Size = new Size(S(w), S(h));
        }

        private void FitToScreen()
        {
            int wantW = S(920);
            int wantH = S(542);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int maxW = Math.Max(S(640), wa.Width - S(16));
            int maxH = Math.Max(S(420), wa.Height - S(40));
            int cw = Math.Min(wantW, maxW);
            int ch = Math.Min(wantH, maxH);
            ClientSize = new Size(cw, ch);
            if (cw < wantW || ch < wantH)
            {
                AutoScroll = true;
                AutoScrollMinSize = new Size(wantW, wantH);
            }
            int x = wa.X + Math.Max(0, (wa.Width - Width) / 2);
            int y = wa.Y + Math.Max(0, (wa.Height - Height) / 2);
            Location = new Point(x, y);
        }

        private static Font F(float size, bool bold)
        {
            return new Font("Segoe UI", size,
                bold ? FontStyle.Bold : FontStyle.Regular);
        }

        private void BuildUi()
        {
            Label header = new Label();
            header.Text = "Сканирование на " + ModelTitle();
            Place(header, 24, 8, 872, 32);
            header.Font = F(18.5F, true);
            header.ForeColor = Color.FromArgb(30, 60, 90);
            header.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(header);

            Label hint = new Label();
            hint.Text = "Положите лист на стекло МФУ и закройте крышку. Потом нажмите зелёную кнопку.";
            Place(hint, 24, 40, 872, 26);
            hint.Font = F(11.5F, false);
            hint.ForeColor = Color.FromArgb(70, 70, 70);
            hint.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(hint);

            GroupBox gbWhat = new GroupBox();
            gbWhat.Text = "Что сканируем?";
            Place(gbWhat, 24, 68, 872, 152);
            gbWhat.Font = F(11.5F, true);
            Controls.Add(gbWhat);

            _rbDocument = new RadioButton();
            _rbDocument.Text = "Обычный документ";
            Place(_rbDocument, 20, 23, 830, 30);
            _rbDocument.Font = F(13F, false);
            _rbDocument.Checked = true;
            gbWhat.Controls.Add(_rbDocument);

            _rbPhoto = new RadioButton();
            _rbPhoto.Text = "Фотография (удаление белых полей вокруг)";
            Place(_rbPhoto, 20, 53, 830, 30);
            _rbPhoto.Font = F(13F, false);
            gbWhat.Controls.Add(_rbPhoto);

            _rbManual = new RadioButton();
            _rbManual.Text = "Выбор части листа";
            Place(_rbManual, 20, 83, 830, 30);
            _rbManual.Font = F(13F, false);
            gbWhat.Controls.Add(_rbManual);

            _rbMono = new RadioButton();
            _rbMono.Text = "Черно-белый документ";
            Place(_rbMono, 20, 113, 830, 30);
            _rbMono.Font = F(13F, false);
            gbWhat.Controls.Add(_rbMono);

            GroupBox gbFormat = new GroupBox();
            gbFormat.Text = "Формат файла";
            Place(gbFormat, 24, 226, 872, 62);
            gbFormat.Font = F(11.5F, true);
            Controls.Add(gbFormat);

            _rbJpg = new RadioButton();
            _rbJpg.Text = "JPG — для фото (рекомендуется)";
            Place(_rbJpg, 20, 22, 270, 30);
            _rbJpg.Font = F(11F, false);
            _rbJpg.Checked = true;
            gbFormat.Controls.Add(_rbJpg);

            _rbPdf = new RadioButton();
            _rbPdf.Text = "PDF — для документов";
            Place(_rbPdf, 310, 22, 255, 30);
            _rbPdf.Font = F(11F, false);
            gbFormat.Controls.Add(_rbPdf);

            _rbPng = new RadioButton();
            _rbPng.Text = "PNG — без потерь";
            Place(_rbPng, 590, 22, 265, 30);
            _rbPng.Font = F(11F, false);
            gbFormat.Controls.Add(_rbPng);

            GroupBox gbWhere = new GroupBox();
            gbWhere.Text = "Куда сохранить?";
            Place(gbWhere, 24, 294, 872, 78);
            gbWhere.Font = F(11.5F, true);
            Controls.Add(gbWhere);

            Label folderTitle = new Label();
            folderTitle.Text = "Файл появится здесь:";
            Place(folderTitle, 16, 22, 300, 20);
            folderTitle.Font = F(10.5F, false);
            gbWhere.Controls.Add(folderTitle);

            _lblFolder = new Label();
            _lblFolder.Text = _outDir;
            Place(_lblFolder, 16, 43, 640, 24);
            _lblFolder.Font = F(11F, false);
            _lblFolder.ForeColor = Color.FromArgb(40, 90, 150);
            _lblFolder.AutoEllipsis = true;
            gbWhere.Controls.Add(_lblFolder);

            _btnFolder = new Button();
            _btnFolder.Text = "Выбрать другую папку";
            Place(_btnFolder, 666, 24, 190, 38);
            _btnFolder.Font = F(11F, false);
            _btnFolder.Click += BtnFolder_Click;
            gbWhere.Controls.Add(_btnFolder);

            _btnScan = new Button();
            _btnScan.Text = "СКАНИРОВАТЬ";
            Place(_btnScan, 24, 380, 872, 54);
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
            Place(_bar, 24, 440, 872, 16);
            _bar.Minimum = 0;
            _bar.Maximum = 100;
            _bar.Value = 0;
            Controls.Add(_bar);

            _lblStatus = new Label();
            _lblStatus.Text = "Всё готово. Нажмите зелёную кнопку, когда лист лежит на стекле.";
            Place(_lblStatus, 24, 460, 872, 30);
            _lblStatus.Font = F(11.5F, false);
            _lblStatus.ForeColor = Color.FromArgb(60, 60, 60);
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.AutoEllipsis = true;
            Controls.Add(_lblStatus);

            _btnOpen = new Button();
            _btnOpen.Text = "Открыть папку с файлами";
            Place(_btnOpen, 24, 498, 300, 36);
            _btnOpen.Font = F(11.5F, false);
            _btnOpen.Click += BtnOpen_Click;
            Controls.Add(_btnOpen);

            _btnHelp = new Button();
            _btnHelp.Text = "Что делать, если не работает?";
            Place(_btnHelp, 340, 498, 250, 36);
            _btnHelp.Font = F(11.5F, false);
            _btnHelp.Click += BtnHelp_Click;
            Controls.Add(_btnHelp);

            _btnExit = new Button();
            _btnExit.Text = "Выйти";
            Place(_btnExit, 606, 498, 290, 36);
            _btnExit.Font = F(11.5F, false);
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
                "Если выбрали «Выбор части листа»:\n" +
                "сначала появится предпросмотр. Обведите нужный кусочек\n" +
                "и нажмите «Сканировать выбранное».\n\n" +
                "Если сканер ещё ни разу не настраивался в Windows,\n" +
                "программа сама скачает официальный драйвер Canon\n" +
                "и попросит один раз нажать «Да» в окне Windows.\n\n" +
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

            int usbState = 0;
            try { usbState = ScannerDevice.CheckUsbscan(); }
            catch { usbState = 0; }

            if (usbState == 1)
            {
                StartScannerSetupIfNeeded();
                return;
            }
            BeginScan();
        }

        private void StartScannerSetupIfNeeded()
        {
            ScannerUsbDevice dev = null;
            try { dev = ScannerDevice.Find(); }
            catch { }
            if (dev == null)
            {
                ShowAlert(
                    "МФУ Canon не найдено.\n\n" +
                    "1. Проверьте, что МФУ включено кнопкой питания.\n" +
                    "2. Проверьте USB-кабель.\n" +
                    "3. Выключите и снова включите МФУ.\n\n" +
                    "Потом нажмите «СКАНИРОВАТЬ» ещё раз.",
                    "Сканер не найден",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            ScannerModel model = ScannerModel.Find(dev.Pid);
            if (model == null)
            {
                string code = "USB\\VID_04A9&PID_" + dev.Pid.ToString("X4") + "&MI_00";
                ShowAlert(
                    "Найдено МФУ Canon другой модели:\n" + code + "\n\n" +
                    "Автоматическая настройка пока умеет только:\n" +
                    "• Canon MF4018 / MF4010\n" +
                    "• Canon MF4320-4350\n\n" +
                    "Программа ничего не устанавливала наугад. " +
                    "Для этой модели нужен официальный драйвер Canon, " +
                    "после него можно снова нажать «СКАНИРОВАТЬ».",
                    "Модель пока не поддерживается",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            DialogResult ans = Alert(
                "Сканер ещё не настроен в Windows.\n\n" +
                "Программа один раз сделает всё сама:\n" +
                "1. Скачает официальный драйвер " + model.DisplayName +
                " с сайта Canon (нужен интернет).\n" +
                "2. Появится окно Windows с запросом — нажмите «Да».\n" +
                "3. Сканер настроится, и сразу начнётся сканирование.\n\n" +
                "Настроить сканер сейчас?",
                "Первый запуск: настройка сканера",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (ans != DialogResult.Yes) return;

            ScanArgs sa = new ScanArgs();
            sa.Stage = WorkStage.Setup;
            sa.Model = model;
            SetBusy(true);
            _btnScan.Text = "НАСТРОЙКА ДРАЙВЕРА...";
            _bar.Style = ProgressBarStyle.Blocks;
            _bar.Value = 0;
            _lblStatus.Text = "Начинаем настройку сканера...";
            _worker.RunWorkerAsync(sa);
        }

        private void BeginScan()
        {
            ScanSettings s = _finalSettings;
            if (_rbManual.Checked)
            {
                ScanSettings preview = new ScanSettings();
                // 150 dpi is already proven on this device and is still fast.
                // Avoid experimental 75 dpi, which can leave the scanner busy.
                preview.Dpi = 150; // proven safe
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
            _bar.Style = ProgressBarStyle.Blocks;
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

            if (args.Stage == WorkStage.Setup)
            {
                try
                {
                    DriverSetup.Ensure(args.Model, delegate(int pct, string text)
                    {
                        w.ReportProgress(pct, text);
                    });
                    e.Result = new ScanResult { Stage = WorkStage.Setup };
                }
                catch (Exception ex)
                {
                    e.Result = new ScanResult { Stage = WorkStage.Setup, Error = ex.Message };
                }
                return;
            }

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
            // Negative percent means "still working, exact progress unknown":
            // show the animated marquee so a long driver setup never looks frozen.
            if (e.ProgressPercentage < 0)
            {
                if (_bar.Style != ProgressBarStyle.Marquee)
                {
                    _bar.Style = ProgressBarStyle.Marquee;
                    _bar.MarqueeAnimationSpeed = 30;
                }
            }
            else
            {
                if (_bar.Style != ProgressBarStyle.Blocks)
                    _bar.Style = ProgressBarStyle.Blocks;
                int value = Math.Max(0, Math.Min(100, e.ProgressPercentage));
                _bar.Value = value;
            }
            string status = e.UserState as string;
            if (status != null)
            {
                _lblStatus.Text = status;
                return;
            }
            string what = _lblStatus.Text.StartsWith("Делаем") ? "предпросмотр" : "сканирование";
            _lblStatus.Text = "Идёт " + what + "... " + Math.Max(0, e.ProgressPercentage) + "%";
        }

        private void Worker_RunWorkerCompleted(object sender, RunWorkerCompletedEventArgs e)
        {
            SetBusy(false);
            if (_bar.Style != ProgressBarStyle.Blocks)
                _bar.Style = ProgressBarStyle.Blocks;
            ScanResult r = e.Result as ScanResult;
            if (r == null || !string.IsNullOrEmpty(r.Error))
            {
                _bar.Value = 0;
                string msg = r == null ? "Неизвестная ошибка." : r.Error;
                _lblStatus.Text = "Не получилось. Прочитайте сообщение на экране.";

                if (r != null && r.Stage == WorkStage.Setup)
                {
                    ShowAlert(msg, "Не получилось настроить сканер",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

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

            if (r.Stage == WorkStage.Setup)
            {
                _bar.Style = ProgressBarStyle.Blocks;
                _bar.Value = 0;
                _lblStatus.Text = "Сканер настроен. Начинаем сканирование...";
                BeginScan();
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
            if (m.Contains("Usbscan0"))
            {
                return "Windows пока не видит сканер.\n\n" +
                       "Нажмите «СКАНИРОВАТЬ» ещё раз — программа сама настроит драйвер.";
            }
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
                    ShowAlert("Папка ещё не создана. Сначала сканируйте.",
                        "Папка не найдена", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                ShowAlert("Не удалось открыть папку:\n" + ex.Message,
                    "Ошибка", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }
}
