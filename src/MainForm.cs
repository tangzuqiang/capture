using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using NAudio.CoreAudioApi;
using Shiying.Voice;

namespace Shiying
{
    sealed class MainForm : Form
    {
        readonly NotifyIcon _tray;
        VoiceAssistant _voice;
        readonly TextBox[] _hotkeyBoxes = new TextBox[6];
        readonly bool[] _hotkeyReady = new bool[6];
        Label _hotkeyHint;
        TextBox _savePath;
        Panel _settingsContent;
        readonly List<Button> _navButtons = new List<Button>();
        int _captureSlot = -1;
        bool _exit;
        bool _tipped;
        string _tipFile;
        UpdateInfo _updateInfo;
        bool _checkingUpdate;
        bool _startupTasksQueued;
        MMDevice _renderDevice;
        VolumeOsdForm _volumeOsd;
        static readonly int[] HotkeyIds = { 1, 2, 3, 4, 5, 6 };
        static readonly string[] HotkeyNames = { "截图", "复制 RGB", "复制网页色", "录屏", "音量加", "音量减" };
        static readonly Rectangle HelpCard = new Rectangle(24, 326, 512, 200);
        const int HeaderHeight = 104;

        public MainForm()
        {
            AppSettings.Load();
            Text = AppInfo.Title;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ClientSize = new Size(770, 630);
            MinimumSize = new Size(720, 560);
            Icon = Theme.AppIcon;
            BackColor = Color.FromArgb(245, 245, 245);
            ForeColor = Color.FromArgb(24, 24, 24);
            DoubleBuffered = true;
            Font = Theme.UiFont();

            BuildSettingsUi();

            _tray = new NotifyIcon();
            _tray.Icon = Theme.TrayIcon();
            _tray.Text = TrayText();
            _tray.Visible = true;
            var menu = new ContextMenuStrip();
            Theme.LightMenu(menu);
            AddTrayItem(menu.Items, "截图", AppSettings.FormatGesture(AppSettings.Gesture), (s, e) => StartCapture());
            AddTrayItem(menu.Items, "自定义/延时截图", "Alt+1", null, false);
            AddTrayItem(menu.Items, "截图并复制", "Ctrl+Alt+1", null, false);
            ToolStripMenuItem pinItem = AddTrayItem(menu.Items, "贴图", "Ctrl+2", (s, e) => PinClipboard());
            ToolStripMenuItem restorePinItem = AddTrayItem(menu.Items, "恢复上次关闭的贴图", "Ctrl+3", (s, e) => PinnedImageForm.RestoreLastClosed());
            ToolStripMenuItem closePinsItem = AddTrayItem(menu.Items, "关闭所有贴图窗口", "Alt+2", (s, e) => PinnedImageForm.CloseAll());
            ToolStripMenuItem togglePinsItem = AddTrayItem(menu.Items, "隐藏/显示所有贴图窗口", "", (s, e) => PinnedImageForm.ToggleAllVisible());
            menu.Items.Add(new ToolStripSeparator());
            AddTrayItem(menu.Items, "禁用快捷键", "", null, false);
            AddTrayItem(menu.Items, "在全屏游戏模式下禁用快捷键", "", null, false);
            menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem pinsItem = AddTraySubmenu(menu.Items, "现有 0 个贴图");
            ToolStripMenuItem pinGroupsItem = AddTraySubmenu(menu.Items, "贴图组");
            AddTrayItem(pinGroupsItem.DropDownItems, "暂无贴图组", "", null, false);
            AddTrayItem(menu.Items, "清除记录", "", null, false);
            AddTrayItem(menu.Items, "配置", "", (s, e) => ShowMain());
            menu.Items.Add(new ToolStripSeparator());
            AddTrayItem(menu.Items, "使用文档", "", null, false);
            AddTrayItem(menu.Items, "检查更新", "", (s, e) => CheckUpdate(true));
            menu.Items.Add(new ToolStripSeparator());
            AddTrayItem(menu.Items, "退出", "", (s, e) => ExitApp());
            menu.Opening += (s, e) =>
            {
                pinItem.Enabled = ClipboardHasImage();
                restorePinItem.Enabled = PinnedImageForm.HasLastClosed;
                closePinsItem.Enabled = PinnedImageForm.OpenCount > 0;
                togglePinsItem.Enabled = PinnedImageForm.OpenCount > 0;
                pinsItem.Text = "现有 " + PinnedImageForm.OpenCount + " 个贴图";
                RebuildPinMenu(pinsItem);
            };
            _tray.ContextMenuStrip = menu;
            _tray.DoubleClick += (s, e) => ShowMain();
            _tray.BalloonTipClicked += (s, e) => OnBalloonClick();

            Shown += (s, e) => QueueStartupTasks();
        }

        void BuildSettingsUi()
        {
            var sidebar = new Panel();
            sidebar.Dock = DockStyle.Left;
            sidebar.Width = 168;
            sidebar.BackColor = Color.FromArgb(248, 248, 248);
            sidebar.Padding = new Padding(12, 38, 8, 8);

            string[] navs =
            {
                "系统", "截图", "贴图", "保存", "标注",
                "快捷键/动作", "内置快捷键", "鼠标", "全局鼠标", "导出/导入"
            };
            for (int i = 0; i < navs.Length; i++)
            {
                Button nav = MakeNavButton(navs[i], i == 0, 12, 48 + i * 42);
                nav.Click += (s, e) => SelectSettingsPage((Button)s);
                _navButtons.Add(nav);
                sidebar.Controls.Add(nav);
            }

            var reset = LightButton("恢复所有默认设置", Color.FromArgb(255, 104, 112), Color.White);
            reset.Location = new Point(16, 582);
            reset.Size = new Size(144, 32);
            reset.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
            reset.Enabled = false;
            sidebar.Controls.Add(reset);

            var content = new Panel();
            content.Dock = DockStyle.Fill;
            content.AutoScroll = true;
            content.BackColor = Color.FromArgb(245, 245, 245);
            _settingsContent = content;

            Controls.Add(content);
            Controls.Add(sidebar);
            BuildSystemPage();
        }

        void BuildSystemPage()
        {
            Panel content = _settingsContent;
            content.Controls.Clear();
            var title = new Label();
            title.Text = "系统";
            title.Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Regular, GraphicsUnit.Point);
            title.ForeColor = Color.Black;
            title.AutoSize = true;
            title.Location = new Point(22, 42);
            title.BackColor = content.BackColor;
            content.Controls.Add(title);

            Panel system = SettingsCard(22, 84, 584, 338);
            AddComboRow(system, "语言", new[] { "跟随系统" }, 0, 22);
            AddCheckRow(system, "忽略复制按键宏", true, 76, null);
            AddRunAtStartupRow(system, 122);
            AddComboRow(system, "右键菜单模式", new[] { "仅图像文件" }, 0, 168);
            AddComboRow(system, "桌面工具栏显示", new[] { "悬浮球模式" }, 0, 224);
            AddCheckRow(system, "以管理员身份运行", false, 280, null);
            content.Controls.Add(system);
        }

        void BuildCaptureSettingsPage()
        {
            Panel content = _settingsContent;
            content.Controls.Clear();
            AddPageTitle(content, "截图");

            Panel capture = SettingsCard(22, 84, 584, 182);
            AddPaceRow(capture, 18);
            AddComboRow(capture, "文字识别引擎", new[] { "本地 OCR" }, 0, 74);
            AddActionButtonsRow(capture, 128);
            content.Controls.Add(capture);
        }

        void BuildSaveSettingsPage()
        {
            Panel content = _settingsContent;
            content.Controls.Clear();
            AddPageTitle(content, "保存");

            Panel save = SettingsCard(22, 84, 584, 136);
            AddSaveFolderRow(save, 18);
            AddComboRow(save, "复制图像为文件", new[] { "自动" }, 0, 74);
            content.Controls.Add(save);
        }

        void BuildHotkeySettingsPage()
        {
            Panel content = _settingsContent;
            content.Controls.Clear();
            AddPageTitle(content, "快捷键/动作");

            Panel hotkeys = SettingsCard(22, 84, 584, 260);
            for (int i = 0; i < _hotkeyBoxes.Length; i++)
            {
                int y = 20 + i * 40;
                hotkeys.Controls.Add(MakeHotkeyLabel(HotkeyNames[i], y));
                _hotkeyBoxes[i] = MakeHotkeyBox(i, y + 2);
                hotkeys.Controls.Add(_hotkeyBoxes[i]);
            }

            _hotkeyHint = new Label();
            _hotkeyHint.AutoSize = false;
            _hotkeyHint.Location = new Point(314, 22);
            _hotkeyHint.Size = new Size(220, 96);
            _hotkeyHint.TextAlign = ContentAlignment.TopLeft;
            _hotkeyHint.ForeColor = Color.FromArgb(105, 105, 105);
            _hotkeyHint.BackColor = Color.White;
            _hotkeyHint.Text = "点击输入框后按下新键";
            hotkeys.Controls.Add(_hotkeyHint);
            content.Controls.Add(hotkeys);
            ShowHotkeyHint();
        }

        void SelectSettingsPage(Button selected)
        {
            for (int i = 0; i < _navButtons.Count; i++)
            {
                bool active = _navButtons[i] == selected;
                _navButtons[i].BackColor = active ? Color.FromArgb(47, 128, 255) : Color.FromArgb(248, 248, 248);
                _navButtons[i].ForeColor = active ? Color.White : Color.FromArgb(35, 35, 35);
            }

            string page = selected.Text.Trim();
            if (page == "贴图")
            {
                BuildPinSettingsPage();
            }
            else if (page == "截图")
            {
                BuildCaptureSettingsPage();
            }
            else if (page == "保存")
            {
                BuildSaveSettingsPage();
            }
            else if (page == "快捷键/动作")
            {
                BuildHotkeySettingsPage();
            }
            else if (page == "系统")
            {
                BuildSystemPage();
            }
            else
            {
                BuildPlaceholderPage(page);
            }
        }

        void BuildPlaceholderPage(string page)
        {
            Panel content = _settingsContent;
            content.Controls.Clear();
            AddPageTitle(content, page);
            Panel card = SettingsCard(22, 84, 584, 92);
            var label = new Label();
            label.Text = "这个分类稍后按 PixPin 继续拆分。";
            label.AutoSize = false;
            label.Location = new Point(20, 28);
            label.Size = new Size(420, 32);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.BackColor = Color.White;
            label.ForeColor = Color.FromArgb(80, 80, 80);
            card.Controls.Add(label);
            content.Controls.Add(card);
        }

        void BuildPinSettingsPage()
        {
            Panel content = _settingsContent;
            content.Controls.Clear();
            AddPageTitle(content, "贴图");

            Panel pin = SettingsCard(22, 84, 584, 884);
            AddComboRow(pin, "支持的贴图类型", new[] { "图像;文本;文件;颜色;LaTeX" }, 0, 22);
            AddCheckRow(pin, "启动时恢复未关闭的贴图", true, 76, null);
            AddCheckRow(pin, "默认文本可选择", true, 122, null);
            AddComboRow(pin, "锁定时禁止操作", new[] { "禁用移动;禁用点击关闭;禁用按键操作" }, 0, 168);
            AddCheckRow(pin, "显示锁定提示", true, 224, null);
            AddCheckRow(pin, "显示菜单快捷键", true, 270, null);
            AddComboRow(pin, "贴图显示位置", new[] { "截图位置" }, 0, 316);
            AddComboRow(pin, "恢复贴图的顺序", new[] { "按关闭时间排序" }, 0, 362);
            AddComboRow(pin, "需要二次确认", new[] { "按键关闭贴图;按键销毁贴图;鼠标关闭" }, 0, 408);
            AddCheckRow(pin, "显示窗口阴影", true, 464, null);
            AddNumberRow(pin, "保留的历史贴图数量", 100, 510);
            AddNumberRow(pin, "贴图窗口默认不透明度", 100, 556);
            AddNumberRow(pin, "使用滚轮调整缩放步长（%）", 10, 602);
            AddNumberRow(pin, "使用滚轮精细调整缩放步长（%）", 1, 648);
            AddTextRow(pin, "文本字体", "微软雅黑, 16", 694);
            AddColorRow(pin, "文本颜色", Color.Black, 740);
            AddColorRow(pin, "背景颜色", Color.White, 786);
            AddCheckRow(pin, "长文本贴图需要确认", true, 832, null);
            content.Controls.Add(pin);

            AddSectionTitle(content, "窗口贴图", 22, 988);
            Panel windowPin = SettingsCard(22, 1029, 584, 58);
            AddCheckRow(windowPin, "隐藏原窗口", false, 14, null);
            content.Controls.Add(windowPin);

            var reset = LightButton("恢复默认设置", Color.FromArgb(245, 164, 54), Color.White);
            reset.Location = new Point(488, 1104);
            reset.Size = new Size(118, 32);
            reset.Enabled = false;
            content.Controls.Add(reset);
        }

        static void AddPageTitle(Control parent, string text)
        {
            var title = new Label();
            title.Text = text;
            title.Font = new Font("Microsoft YaHei UI", 16f, FontStyle.Regular, GraphicsUnit.Point);
            title.ForeColor = Color.Black;
            title.AutoSize = true;
            title.Location = new Point(22, 42);
            title.BackColor = parent.BackColor;
            parent.Controls.Add(title);
        }

        static Button MakeNavButton(string text, bool active, int x, int y)
        {
            var button = new Button();
            button.Text = "  " + text;
            button.TextAlign = ContentAlignment.MiddleLeft;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.Location = new Point(x, y);
            button.Size = new Size(124, 36);
            button.BackColor = active ? Color.FromArgb(47, 128, 255) : Color.FromArgb(248, 248, 248);
            button.ForeColor = active ? Color.White : Color.FromArgb(35, 35, 35);
            button.Cursor = Cursors.Hand;
            button.TabStop = false;
            return button;
        }

        static Panel SettingsCard(int x, int y, int width, int height)
        {
            var panel = new Panel();
            panel.Location = new Point(x, y);
            panel.Size = new Size(width, height);
            panel.BackColor = Color.White;
            panel.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            return panel;
        }

        static void AddSectionTitle(Control parent, string text, int x, int y)
        {
            var label = new Label();
            label.Text = text;
            label.Font = new Font("Microsoft YaHei UI", 14f, FontStyle.Regular, GraphicsUnit.Point);
            label.ForeColor = Color.Black;
            label.AutoSize = true;
            label.Location = new Point(x, y);
            label.BackColor = parent.BackColor;
            parent.Controls.Add(label);
        }

        static void AddRowLabel(Control parent, string text, int y)
        {
            var label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.Location = new Point(20, y);
            label.Size = new Size(210, 30);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.ForeColor = Color.Black;
            label.BackColor = Color.White;
            parent.Controls.Add(label);
        }

        static void AddSeparator(Control parent, int y)
        {
            var line = new Panel();
            line.BackColor = Color.FromArgb(232, 232, 232);
            line.Location = new Point(20, y);
            line.Size = new Size(544, 1);
            line.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
            parent.Controls.Add(line);
        }

        static ComboBox LightCombo(string[] items, int selected)
        {
            var combo = new ComboBox();
            combo.DropDownStyle = ComboBoxStyle.DropDownList;
            combo.FlatStyle = FlatStyle.Flat;
            combo.BackColor = Color.White;
            combo.ForeColor = Color.Black;
            combo.Font = Theme.UiFont();
            combo.Size = new Size(202, 28);
            combo.Items.AddRange(items);
            combo.SelectedIndex = Math.Max(0, Math.Min(selected, combo.Items.Count - 1));
            return combo;
        }

        static void AddComboRow(Control parent, string label, string[] items, int selected, int y)
        {
            AddRowLabel(parent, label, y + 1);
            ComboBox combo = LightCombo(items, selected);
            combo.Location = new Point(298, y);
            parent.Controls.Add(combo);
            AddSeparator(parent, y + 43);
        }

        static void AddNumberRow(Control parent, string label, int value, int y)
        {
            AddRowLabel(parent, label, y + 1);
            var number = new NumericUpDown();
            number.Location = new Point(298, y);
            number.Size = new Size(98, 28);
            number.Minimum = 0;
            number.Maximum = 9999;
            number.Value = Math.Max(number.Minimum, Math.Min(number.Maximum, value));
            number.Font = Theme.UiFont();
            number.BackColor = Color.White;
            number.ForeColor = Color.Black;
            parent.Controls.Add(number);
            AddSeparator(parent, y + 43);
        }

        static void AddTextRow(Control parent, string label, string value, int y)
        {
            AddRowLabel(parent, label, y + 1);
            var box = new TextBox();
            box.Location = new Point(298, y + 1);
            box.Size = new Size(126, 26);
            box.Text = value;
            box.Font = Theme.UiFont();
            box.ReadOnly = true;
            box.BackColor = Color.White;
            box.ForeColor = Color.Black;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.TabStop = false;
            parent.Controls.Add(box);
            AddSeparator(parent, y + 43);
        }

        static void AddColorRow(Control parent, string label, Color color, int y)
        {
            AddRowLabel(parent, label, y + 1);
            var button = LightButton("默认颜色", Color.FromArgb(245, 245, 245), Color.Black);
            button.Location = new Point(298, y);
            button.Size = new Size(120, 30);
            button.Enabled = false;
            var swatch = new Panel();
            swatch.Location = new Point(310, y + 8);
            swatch.Size = new Size(14, 14);
            swatch.BackColor = color;
            swatch.BorderStyle = BorderStyle.FixedSingle;
            parent.Controls.Add(button);
            parent.Controls.Add(swatch);
            swatch.BringToFront();
            AddSeparator(parent, y + 43);
        }

        static void AddRunAtStartupRow(Control parent, int y)
        {
            var box = new CheckBox();
            box.Text = "开机后自动启动";
            box.AutoSize = true;
            box.ForeColor = Color.Black;
            box.BackColor = Color.White;
            box.Location = new Point(18, y + 3);
            box.TabStop = false;
            box.Checked = StartupRegistration.IsEnabled();
            box.CheckedChanged += (s, e) =>
            {
                var toggle = (CheckBox)s;
                if (toggle.Checked)
                {
                    string error;
                    if (!StartupRegistration.TryEnable(out error))
                    {
                        toggle.Checked = false;
                        MessageBox.Show(
                            string.IsNullOrEmpty(error) ? "无法写入开机启动项。" : error,
                            "拾影",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                    }

                    return;
                }

                string disableError;
                if (!StartupRegistration.TryDisable(out disableError))
                {
                    toggle.Checked = true;
                    MessageBox.Show(
                        string.IsNullOrEmpty(disableError) ? "无法删除开机启动项。" : disableError,
                        "拾影",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };
            parent.Controls.Add(box);
            AddSeparator(parent, y + 42);
        }

        static void AddCheckRow(Control parent, string label, bool isChecked, int y, EventHandler changed)
        {
            var box = new CheckBox();
            box.Text = label;
            box.Checked = isChecked;
            box.AutoSize = true;
            box.ForeColor = Color.Black;
            box.BackColor = Color.White;
            box.Location = new Point(18, y + 3);
            box.TabStop = false;
            if (changed != null)
            {
                box.CheckedChanged += changed;
            }

            parent.Controls.Add(box);
            AddSeparator(parent, y + 42);
        }

        static Button LightButton(string text, Color back, Color fore)
        {
            var button = new Button();
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderSize = 0;
            button.BackColor = back;
            button.ForeColor = fore;
            button.Cursor = Cursors.Hand;
            button.TabStop = false;
            return button;
        }

        void AddSaveFolderRow(Control parent, int y)
        {
            AddRowLabel(parent, "截图文件保存位置", y + 1);
            _savePath = new TextBox();
            _savePath.Location = new Point(198, y + 2);
            _savePath.Size = new Size(252, 26);
            _savePath.Font = Theme.UiFont();
            _savePath.ReadOnly = true;
            _savePath.BackColor = Color.White;
            _savePath.ForeColor = Color.Black;
            _savePath.BorderStyle = BorderStyle.FixedSingle;
            _savePath.TabStop = false;
            parent.Controls.Add(_savePath);
            ShowSaveFolder();

            var pick = LightButton("选择", Color.FromArgb(245, 245, 245), Color.Black);
            pick.Location = new Point(460, y);
            pick.Size = new Size(52, 30);
            pick.Click += (s, e) => PickSaveFolder();
            parent.Controls.Add(pick);

            var open = LightButton("打开", Color.FromArgb(245, 245, 245), Color.Black);
            open.Location = new Point(516, y);
            open.Size = new Size(52, 30);
            open.Click += (s, e) => OpenSaveFolder();
            parent.Controls.Add(open);
            AddSeparator(parent, y + 43);
        }

        void AddPaceRow(Control parent, int y)
        {
            AddRowLabel(parent, "滚动节奏", y + 1);
            ComboBox pace = LightCombo(new[] { "慢，更稳", "标准", "快" }, AppSettings.Pace == ScrollPace.Slow ? 0 : AppSettings.Pace == ScrollPace.Fast ? 2 : 1);
            pace.Location = new Point(298, y);
            pace.SelectedIndexChanged += (s, e) =>
            {
                if (pace.SelectedIndex == 0) AppSettings.Pace = ScrollPace.Slow;
                else if (pace.SelectedIndex == 2) AppSettings.Pace = ScrollPace.Fast;
                else AppSettings.Pace = ScrollPace.Normal;
                AppSettings.Save();
            };
            parent.Controls.Add(pace);
            AddSeparator(parent, y + 43);
        }

        void AddActionButtonsRow(Control parent, int y)
        {
            AddCheckRow(parent, "录屏带系统声音", AppSettings.RecordSystemAudio, y, (s, e) =>
            {
                AppSettings.RecordSystemAudio = ((CheckBox)s).Checked;
                AppSettings.Save();
            });
            CheckBox mic = new CheckBox();
            mic.Text = "麦克风";
            mic.Checked = AppSettings.RecordMicrophone;
            mic.AutoSize = true;
            mic.ForeColor = Color.Black;
            mic.BackColor = Color.White;
            mic.Location = new Point(180, y + 3);
            mic.CheckedChanged += (s, e) =>
            {
                AppSettings.RecordMicrophone = mic.Checked;
                AppSettings.Save();
            };
            parent.Controls.Add(mic);

            var model = LightButton("翻译模型配置", Color.FromArgb(47, 128, 255), Color.White);
            model.Location = new Point(298, y - 2);
            model.Size = new Size(112, 32);
            model.Click += (s, e) => ModelForm.Edit(this);
            parent.Controls.Add(model);
        }

        public void StartInTray()
        {
            ShowInTaskbar = false;
            WindowState = FormWindowState.Minimized;
            IntPtr unused = Handle;
            QueueStartupTasks();
        }

        static ToolStripMenuItem AddTrayItem(ToolStripItemCollection items, string text, string shortcut, EventHandler click, bool enabled = true)
        {
            var item = new ToolStripMenuItem(text);
            item.ShortcutKeyDisplayString = shortcut;
            item.Enabled = enabled;
            if (click != null)
            {
                item.Click += click;
            }

            items.Add(item);
            return item;
        }

        static ToolStripMenuItem AddTraySubmenu(ToolStripItemCollection items, string text)
        {
            var item = new ToolStripMenuItem(text);
            items.Add(item);
            return item;
        }

        void SetUpdateServer(string server)
        {
            string selected = AppSettings.NormalizeUpdateServer(server);
            if (AppSettings.UpdateServer == selected)
            {
                return;
            }

            AppSettings.UpdateServer = selected;
            AppSettings.LastUpdateCheck = DateTime.MinValue;
            _updateInfo = null;
            AppSettings.Save();
            Tip("更新服务器已切换为 " + selected);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            for (int i = 0; i < HotkeyIds.Length; i++)
            {
                RegisterSlot(i, GestureOf(i));
            }

            ShowHotkeyHint();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            for (int i = 0; i < HotkeyIds.Length; i++)
            {
                if (_hotkeyReady[i])
                {
                    NativeMethods.UnregisterHotKey(Handle, HotkeyIds[i]);
                    _hotkeyReady[i] = false;
                }
            }

            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotkeyIds[0])
                {
                    BeginInvoke(new Action(StartCapture));
                }
                else if (id == HotkeyIds[1])
                {
                    BeginInvoke(new Action(() => CopyCursorColor(false)));
                }
                else if (id == HotkeyIds[2])
                {
                    BeginInvoke(new Action(() => CopyCursorColor(true)));
                }
                else if (id == HotkeyIds[3])
                {
                    BeginInvoke(new Action(ToggleRecord));
                }
                else if (id == HotkeyIds[4])
                {
                    ChangeVolume(5);
                }
                else if (id == HotkeyIds[5])
                {
                    ChangeVolume(-5);
                }
            }

            base.WndProc(ref m);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exit && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                ShowInTaskbar = false;
                Hide();
                if (!_tipped)
                {
                    _tipped = true;
                    Tip(_hotkeyReady[0]
                        ? "程序仍在托盘中，按 " + AppSettings.FormatGesture(AppSettings.Gesture) + " 开始截图。"
                        : "程序仍在托盘中，可从托盘菜单开始截图。");
                }

                return;
            }

            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_voice != null)
            {
                _voice.Dispose();
                _voice = null;
            }

            if (_volumeOsd != null)
            {
                _volumeOsd.Dispose();
                _volumeOsd = null;
            }

            if (_renderDevice != null)
            {
                _renderDevice.Dispose();
                _renderDevice = null;
            }

            _tray.Visible = false;
            _tray.Dispose();
            base.OnFormClosed(e);
        }

        public void Tip(string text)
        {
            if (_tray != null && text != null)
            {
                _tipFile = null;
                _tray.ShowBalloonTip(1600, "拾影", text, ToolTipIcon.Info);
            }
        }

        public void TipFile(string text, string path)
        {
            if (_tray != null && text != null)
            {
                _tipFile = path;
                _tray.ShowBalloonTip(4000, "拾影", text, ToolTipIcon.Info);
            }
        }

        void OpenTipFile()
        {
            string path = _tipFile;
            _tipFile = null;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            {
                return;
            }

            try
            {
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            catch
            {
            }
        }

        void StartCapture()
        {
            if (ScrollSession.Active)
            {
                ScrollSession.Finish();
                return;
            }

            if (OverlayForm.TryStopLong())
            {
                return;
            }

            if (RecordSession.Active)
            {
                RecordSession.Stop(this);
                return;
            }

            OverlayForm.Run(this);
        }

        void ToggleRecord()
        {
            if (ScrollSession.Active)
            {
                return;
            }

            if (RecordSession.Active)
            {
                RecordSession.Stop(this);
                return;
            }

            if (!OverlayForm.TryStartRecord())
            {
                OverlayForm.Run(this, true);
            }
        }

        // 语音助手：麦克风 -> Vosk 识别 -> 命令匹配，播报用 sherpa-onnx VITS。
        // 模型不随安装包发布，缺了就弹出下载框（也可从托盘菜单「下载语音模型」进来）。
        void ToggleVoice()
        {
            if (_voice == null)
            {
                string models = VoiceOptions.DefaultModelsDir();
                if (!VoiceModelInstaller.Ready(models))
                {
                    if (!VoiceModelForm.Ensure(Visible ? this : null, VoiceModelInstaller.TargetDir()))
                    {
                        Tip("语音助手还没装模型，可以从托盘菜单「下载语音模型…」再试");
                        return;
                    }

                    // 安装版写不进 Program Files，模型会落在 %LOCALAPPDATA%，重新探测一次
                    models = VoiceOptions.DefaultModelsDir();
                }

                VoiceOptions options = VoiceOptions.Load(models);
                string missing = options.MissingHint();
                if (missing.Length > 0)
                {
                    Tip(missing);
                    return;
                }

                _voice = new VoiceAssistant(options);
                _voice.CommandRecognized += OnVoiceCommand;
                _voice.Heard += delegate (object s, string text)
                {
                    RunOnUi(delegate
                    {
                        if (_voice != null)
                        {
                            _voice.Say("无效指令");
                        }
                    });
                };
                _voice.Error += delegate (object s, string message)
                {
                    RunOnUi(delegate { Tip("语音助手：" + message); });
                };
            }

            if (_voice.IsListening)
            {
                _voice.Stop();
                Tip("语音助手已停止");
                return;
            }

            _voice.Start(-1);
            if (_voice.IsListening)
            {
                Tip("语音助手已开启：请先说“超级计算机”，再说截图、关机或声音大小");
                _voice.Say("语音助手已开启");
            }
        }

        void OnVoiceCommand(object sender, VoiceCommandMatch match)
        {
            RunOnUi(delegate { HandleVoiceCommand(match); });
        }

        // 托盘菜单：手动进入模型下载（用户可能想提前下好，或者换了电脑）
        void DownloadVoiceModels()
        {
            string target = VoiceModelInstaller.TargetDir();
            if (VoiceModelInstaller.Ready(target))
            {
                Tip("语音模型已就绪：" + target);
                return;
            }

            VoiceModelForm.Ensure(Visible ? this : null, target);
        }

        void HandleVoiceCommand(VoiceCommandMatch match)
        {
            if (match == null)
            {
                return;
            }
            bool acknowledge = false;

            if (_voice != null && RecordSession.Active)
            {
                // 录屏中不再响应截图类命令，避免两套界面打架
                if (match.Intent == "capture" || match.Intent == "record_start")
                {
                    Tip("正在录屏，先停止录屏再说");
                    return;
                }
            }

            switch (match.Intent)
            {
                case "wake":
                    if (_voice != null)
                    {
                        _voice.Say("您说");
                    }
                    break;
                case "capture":
                    StartCapture();
                    acknowledge = true;
                    break;
                case "record_start":
                    if (!RecordSession.Active)
                    {
                        ToggleRecord();
                        acknowledge = true;
                    }
                    break;
                case "record_stop":
                    if (RecordSession.Active)
                    {
                        ToggleRecord();
                        acknowledge = true;
                    }
                    break;
                case "stop_talking":
                case "cancel":
                    if (_voice != null)
                    {
                        _voice.ShutUp();
                    }
                    break;
                case "wake_exit":
                    if (_voice != null)
                    {
                        _voice.ExitWakeState();
                    }
                    acknowledge = true;
                    break;
                case "save":
                    Tip("请在截图/录屏界面里保存，或按 Enter");
                    acknowledge = true;
                    break;
                case "ocr":
                    Tip("先截图，再到结果窗口点文字识别");
                    acknowledge = true;
                    break;
                case "shutdown":
                    Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    acknowledge = true;
                    break;
                case "volume_up":
                    acknowledge = ChangeVolume(match.Value);
                    break;
                case "volume_down":
                    acknowledge = ChangeVolume(-match.Value);
                    break;
                case "volume_set":
                    acknowledge = SetVolume(match.Value);
                    break;
            }

            if (acknowledge && _voice != null)
            {
                _voice.Say("好的");
            }
        }

        // 缓存默认渲染设备，避免每次按快捷键都重新枚举音频设备造成卡顿；
        // 设备拔出或失效时在 GetRenderDevice 里重新枚举。
        MMDevice GetRenderDevice()
        {
            if (_renderDevice != null && _renderDevice.State == DeviceState.Active)
            {
                return _renderDevice;
            }

            if (_renderDevice != null)
            {
                _renderDevice.Dispose();
                _renderDevice = null;
            }

            var enumerator = new MMDeviceEnumerator();
            _renderDevice = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return _renderDevice;
        }

        static int ReadVolume(MMDevice device)
        {
            return (int)Math.Round(device.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
        }

        static void WriteVolume(MMDevice device, int value)
        {
            int volume = Math.Max(0, Math.Min(100, value));
            device.AudioEndpointVolume.MasterVolumeLevelScalar = volume / 100f;
        }

        bool ChangeVolume(int delta)
        {
            try
            {
                MMDevice device = GetRenderDevice();
                WriteVolume(device, ReadVolume(device) + delta);
                ShowVolumeOsd(ReadVolume(device));
                return true;
            }
            catch (Exception ex)
            {
                Tip("调整音量失败：" + ex.Message);
                return false;
            }
        }

        bool SetVolume(int value)
        {
            try
            {
                MMDevice device = GetRenderDevice();
                WriteVolume(device, value);
                ShowVolumeOsd(ReadVolume(device));
                return true;
            }
            catch (Exception ex)
            {
                Tip("调整音量失败：" + ex.Message);
                return false;
            }
        }

        void ShowVolumeOsd(int percent)
        {
            if (_volumeOsd == null)
            {
                _volumeOsd = new VolumeOsdForm();
            }
            _volumeOsd.ShowVolume(percent);
        }

        void RunOnUi(Action action)
        {
            if (action == null)
            {
                return;
            }
            if (!IsHandleCreated)
            {
                return;
            }
            if (InvokeRequired)
            {
                BeginInvoke(action);
            }
            else
            {
                action();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_captureSlot >= 0)
            {
                Keys key = keyData & Keys.KeyCode;
                Keys mods = keyData & Keys.Modifiers;
                if (key == Keys.Escape)
                {
                    CancelCapture();
                    return true;
                }

                if (IsModifier(key))
                {
                    return true;
                }

                if (key != Keys.None && mods != Keys.None)
                {
                    ApplyGesture(mods | key);
                    return true;
                }

                _hotkeyHint.Text = "需要带上 Ctrl、Alt 或 Shift";
                _hotkeyHint.ForeColor = Theme.Danger;
                return true;
            }

            return base.ProcessCmdKey(ref msg, keyData);
        }

        void BeginCapture(int slot)
        {
            if (_captureSlot >= 0 && _captureSlot != slot)
            {
                CancelCapture();
            }

            _captureSlot = slot;
            if (_hotkeyReady[slot])
            {
                NativeMethods.UnregisterHotKey(Handle, HotkeyIds[slot]);
                _hotkeyReady[slot] = false;
            }

            _hotkeyBoxes[slot].Text = "请按下组合键";
            _hotkeyHint.Text = "Esc 取消";
            _hotkeyHint.ForeColor = Theme.SubText;
        }

        void CancelCapture()
        {
            int slot = _captureSlot;
            if (slot < 0)
            {
                return;
            }

            _captureSlot = -1;
            if (!_hotkeyReady[slot])
            {
                RegisterSlot(slot, GestureOf(slot));
            }

            _hotkeyBoxes[slot].Text = AppSettings.FormatGesture(GestureOf(slot));
            ShowHotkeyHint();
        }

        void ShowHotkeyHint()
        {
            if (_hotkeyHint == null)
            {
                return;
            }

            string problem = null;
            for (int i = 0; i < _hotkeyReady.Length; i++)
            {
                if (!_hotkeyReady[i])
                {
                    problem = HotkeyNames[i] + " 快捷键被占用";
                    break;
                }
            }

            if (problem == null)
            {
                _hotkeyHint.Text = "点击输入框后按下新键";
                _hotkeyHint.ForeColor = Theme.SubText;
            }
            else
            {
                _hotkeyHint.Text = problem;
                _hotkeyHint.ForeColor = Theme.Danger;
            }
        }

        void ApplyGesture(Keys gesture)
        {
            int slot = _captureSlot;
            if (slot < 0)
            {
                return;
            }

            gesture = AppSettings.Normalize(gesture);
            _captureSlot = -1;
            if (!AppSettings.IsValidGesture(gesture))
            {
                if (!_hotkeyReady[slot])
                {
                    RegisterSlot(slot, GestureOf(slot));
                }

                _hotkeyBoxes[slot].Text = AppSettings.FormatGesture(GestureOf(slot));
                _hotkeyHint.Text = "需要带上 Ctrl、Alt 或 Shift";
                _hotkeyHint.ForeColor = Theme.Danger;
                return;
            }

            for (int i = 0; i < HotkeyIds.Length; i++)
            {
                if (i != slot && GestureOf(i) == gesture)
                {
                    if (!_hotkeyReady[slot])
                    {
                        RegisterSlot(slot, GestureOf(slot));
                    }

                    _hotkeyBoxes[slot].Text = AppSettings.FormatGesture(GestureOf(slot));
                    _hotkeyHint.Text = "已用于" + HotkeyNames[i];
                    _hotkeyHint.ForeColor = Theme.Danger;
                    return;
                }
            }

            if (gesture == GestureOf(slot))
            {
                if (!_hotkeyReady[slot])
                {
                    RegisterSlot(slot, gesture);
                }

                _hotkeyBoxes[slot].Text = AppSettings.FormatGesture(gesture);
                ShowHotkeyHint();
                return;
            }

            if (!RegisterSlot(slot, gesture))
            {
                RegisterSlot(slot, GestureOf(slot));
                _hotkeyBoxes[slot].Text = AppSettings.FormatGesture(GestureOf(slot));
                _hotkeyHint.Text = "这个组合已被占用";
                _hotkeyHint.ForeColor = Theme.Danger;
                return;
            }

            SetGesture(slot, gesture);
            AppSettings.Save();
            _hotkeyBoxes[slot].Text = AppSettings.FormatGesture(gesture);
            _tray.Text = TrayText();
            _hotkeyHint.Text = "已记住，下次仍有效";
            _hotkeyHint.ForeColor = Theme.SubText;
        }

        bool RegisterSlot(int slot, Keys gesture)
        {
            if (_hotkeyReady[slot])
            {
                NativeMethods.UnregisterHotKey(Handle, HotkeyIds[slot]);
                _hotkeyReady[slot] = false;
            }

            if (!IsHandleCreated || !AppSettings.IsValidGesture(gesture))
            {
                return false;
            }

            _hotkeyReady[slot] = NativeMethods.RegisterHotKey(
                Handle,
                HotkeyIds[slot],
                AppSettings.NativeModifiers(gesture),
                (uint)(gesture & Keys.KeyCode));
            return _hotkeyReady[slot];
        }

        void CopyCursorColor(bool web)
        {
            Color color;
            if (!OverlayForm.TryGetCursorColor(out color))
            {
                Point point = Cursor.Position;
                try
                {
                    using (Bitmap pixel = ScreenGrab.Capture(new Rectangle(point.X, point.Y, 1, 1)))
                    {
                        color = pixel.GetPixel(0, 0);
                    }
                }
                catch
                {
                    Tip("取色失败");
                    return;
                }
            }

            string text = web ? ColorText.Hex(color) : ColorText.Rgb(color);
            try
            {
                ScreenGrab.CopyText(text);
            }
            catch (Exception ex)
            {
                Tip(ex.Message);
                return;
            }

            if (!OverlayForm.NotifyCopied(text))
            {
                Tip("已复制 " + text);
            }
        }

        Label MakeHotkeyLabel(string text, int y)
        {
            var label = new Label();
            label.Text = text;
            label.AutoSize = false;
            label.Location = new Point(20, y);
            label.Size = new Size(94, 28);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.ForeColor = Color.Black;
            label.BackColor = Color.White;
            return label;
        }

        static CheckBox AudioToggle(string text, int x, bool on, Action<bool> apply)
        {
            var box = new CheckBox();
            box.Text = text;
            box.AutoSize = true;
            box.Checked = on;
            box.ForeColor = Theme.SubText;
            box.BackColor = Theme.Page;
            box.Location = new Point(x, 273);
            box.TabStop = false;
            box.CheckedChanged += (s, e) =>
            {
                apply(box.Checked);
                AppSettings.Save();
            };
            return box;
        }

        TextBox MakeHotkeyBox(int slot, int y)
        {
            var box = new TextBox();
            box.Location = new Point(124, y);
            box.Size = new Size(180, 26);
            box.Font = Theme.UiFont();
            box.ReadOnly = true;
            box.ShortcutsEnabled = false;
            box.BackColor = Color.White;
            box.ForeColor = Color.Black;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Cursor = Cursors.Hand;
            box.TabStop = false;
            box.Text = AppSettings.FormatGesture(GestureOf(slot));
            box.Enter += (s, e) => BeginCapture(slot);
            box.MouseDown += (s, e) => BeginCapture(slot);
            box.Leave += (s, e) =>
            {
                if (_captureSlot == slot)
                {
                    CancelCapture();
                }
            };
            return box;
        }

        static Keys GestureOf(int slot)
        {
            if (slot == 1) return AppSettings.GestureRgb;
            if (slot == 2) return AppSettings.GestureWeb;
            if (slot == 3) return AppSettings.GestureRecord;
            if (slot == 4) return AppSettings.GestureVolumeUp;
            if (slot == 5) return AppSettings.GestureVolumeDown;
            return AppSettings.Gesture;
        }

        static void SetGesture(int slot, Keys gesture)
        {
            if (slot == 1) AppSettings.GestureRgb = gesture;
            else if (slot == 2) AppSettings.GestureWeb = gesture;
            else if (slot == 3) AppSettings.GestureRecord = gesture;
            else if (slot == 4) AppSettings.GestureVolumeUp = gesture;
            else if (slot == 5) AppSettings.GestureVolumeDown = gesture;
            else AppSettings.Gesture = gesture;
        }

        static bool IsModifier(Keys key)
        {
            return key == Keys.ControlKey || key == Keys.Menu || key == Keys.ShiftKey || key == Keys.LWin || key == Keys.RWin;
        }

        static string TrayText()
        {
            string text = AppInfo.Title + "  " + AppSettings.FormatGesture(AppSettings.Gesture);
            if (text.Length > 63)
            {
                text = text.Substring(0, 63);
            }

            return text;
        }

        void PickSaveFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "选择截图文件保存位置";
                dialog.ShowNewFolderButton = true;
                string current = AppSettings.SaveDirectory();
                if (!string.IsNullOrEmpty(current))
                {
                    dialog.SelectedPath = current;
                }

                if (dialog.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(dialog.SelectedPath))
                {
                    return;
                }

                AppSettings.SaveFolder = dialog.SelectedPath;
                AppSettings.Save();
                ShowSaveFolder();
            }
        }

        void ShowSaveFolder()
        {
            string folder = string.IsNullOrEmpty(AppSettings.SaveFolder) ? AppSettings.SaveDirectory() : AppSettings.SaveFolder;
            _savePath.Text = folder;
            if (_savePath.Text.Length > 0)
            {
                _savePath.SelectionStart = _savePath.Text.Length;
            }
        }

        void OpenSaveFolder()
        {
            string folder = _savePath.Text;
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(folder);
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开目录：" + ex.Message, "拾影", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        static void DrawFolder(Graphics g, Rectangle bounds, Color color)
        {
            float x = bounds.X + (bounds.Width - 16) / 2f;
            float y = bounds.Y + (bounds.Height - 13) / 2f;
            using (var path = new GraphicsPath())
            using (var pen = new Pen(color, 1.5f))
            {
                pen.LineJoin = LineJoin.Round;
                path.AddLine(x, y + 12, x, y + 1);
                path.AddLine(x, y + 1, x + 5.5f, y + 1);
                path.AddLine(x + 5.5f, y + 1, x + 7.5f, y + 3);
                path.AddLine(x + 7.5f, y + 3, x + 16, y + 3);
                path.AddLine(x + 16, y + 3, x + 16, y + 12);
                path.CloseFigure();
                g.DrawPath(pen, path);
                g.DrawLine(pen, x, y + 5.5f, x + 16, y + 5.5f);
            }
        }

        static bool ClipboardHasImage()
        {
            try
            {
                return Clipboard.ContainsImage();
            }
            catch
            {
                return false;
            }
        }

        void PinClipboard()
        {
            Image image = null;
            try
            {
                image = Clipboard.GetImage();
                if (image == null)
                {
                    Tip("剪贴板没有图片");
                    return;
                }

                Point point = Cursor.Position;
                PinnedImageForm.Pin(new Bitmap(image), new Point(point.X + 12, point.Y + 12));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "贴图", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                if (image != null)
                {
                    image.Dispose();
                }
            }
        }

        static void RebuildPinMenu(ToolStripMenuItem menu)
        {
            menu.DropDownItems.Clear();
            PinnedImageForm[] pins = PinnedImageForm.Snapshot();
            if (pins.Length == 0)
            {
                AddTrayItem(menu.DropDownItems, "暂无贴图", "", null, false);
                return;
            }

            for (int i = 0; i < pins.Length; i++)
            {
                PinnedImageForm pin = pins[i];
                ToolStripMenuItem item = AddTrayItem(menu.DropDownItems, "贴图 " + (i + 1), "", null);
                item.Click += (s, e) =>
                {
                    if (pin.IsDisposed)
                    {
                        return;
                    }

                    pin.Show();
                    pin.Activate();
                };
            }
        }

        void ShowMain()
        {
            ShowInTaskbar = true;
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        void QueueStartupTasks()
        {
            if (_startupTasksQueued)
            {
                return;
            }

            _startupTasksQueued = true;
            BeginInvoke(new Action(AutoCheckUpdate));
            // 预先建好音量 OSD 窗体并隐藏，避免第一次按快捷键时才创建句柄造成卡顿。
            BeginInvoke(new Action(PreloadVolumeOsd));
        }

        void PreloadVolumeOsd()
        {
            if (_volumeOsd == null)
            {
                _volumeOsd = new VolumeOsdForm();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Color.FromArgb(245, 245, 245));
        }

        void OnBalloonClick()
        {
            UpdateInfo info = _updateInfo;
            if (info != null)
            {
                _updateInfo = null;
                RunUpdateFlow(info);
                return;
            }

            OpenTipFile();
        }

        void AutoCheckUpdate()
        {
            if (!AppSettings.AutoCheckUpdate)
            {
                return;
            }

            if (AppSettings.LastUpdateCheck != DateTime.MinValue
                && DateTime.UtcNow - AppSettings.LastUpdateCheck < TimeSpan.FromHours(6))
            {
                return;
            }

            CheckUpdate(false);
        }

        void CheckUpdate(bool manual)
        {
            if (_checkingUpdate)
            {
                if (manual)
                {
                    Tip("正在检查更新…");
                }

                return;
            }

            _checkingUpdate = true;
            if (manual)
            {
                Tip("正在检查更新…");
            }

            var thread = new Thread(() =>
            {
                UpdateInfo info = null;
                string error = null;
                try
                {
                    info = Updater.Fetch();
                }
                catch (Exception ex)
                {
                    error = ex.Message;
                }

                Ui(() =>
                {
                    _checkingUpdate = false;
                    HandleUpdateResult(info, error, manual);
                });
            });
            thread.IsBackground = true;
            thread.Start();
        }

        void HandleUpdateResult(UpdateInfo info, string error, bool manual)
        {
            AppSettings.LastUpdateCheck = DateTime.UtcNow;
            AppSettings.Save();

            if (error != null || info == null)
            {
                if (manual)
                {
                    MessageBox.Show(this, "检查更新失败：" + (error == null ? "未知错误" : error), "拾影", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                return;
            }

            if (!Updater.IsNewer(info.Version, AppInfo.Version))
            {
                if (manual)
                {
                    MessageBox.Show(this, "当前已是最新版本 v" + (AppInfo.Version.Length > 0 ? AppInfo.Version : "未知") + "。", "拾影", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }

                return;
            }

            if (!manual && AppSettings.SkipVersion == info.Version)
            {
                return;
            }

            if (!manual)
            {
                _updateInfo = info;
                if (_tray != null)
                {
                    _tray.ShowBalloonTip(6000, "拾影", "发现新版本 " + info.Display + "，点此更新", ToolTipIcon.Info);
                }

                return;
            }

            RunUpdateFlow(info);
        }

        void RunUpdateFlow(UpdateInfo info)
        {
            if (RecordSession.Active)
            {
                Tip("正在录屏，请先停止录屏再更新");
                return;
            }

            using (var form = new UpdateForm(info))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    ExitApp();
                }
            }
        }

        void Ui(Action action)
        {
            if (IsDisposed || !IsHandleCreated)
            {
                return;
            }

            try
            {
                BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
            }
        }

        void ExitApp()
        {
            if (RecordSession.Active)
            {
                Tip("正在录屏，请先停止录屏再退出");
                return;
            }

            _exit = true;
            Close();
        }
    }
}
