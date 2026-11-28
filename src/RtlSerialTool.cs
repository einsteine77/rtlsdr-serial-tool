// RTL-SDR Serial Tool - change the EEPROM serial number of RTL2832U dongles on Windows.
// Builds with the C# 5 compiler that ships with .NET Framework 4.x (see build.bat).
// Requires rtlsdr.dll (+ libusb-1.0.dll) next to the exe, and the dongle on the WinUSB driver (Zadig).

using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("RTL-SDR Serial Tool")]
[assembly: System.Reflection.AssemblyProduct("RTL-SDR Serial Tool")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]

namespace RtlSerialTool
{
    // ------------------------------------------------------------------ librtlsdr P/Invoke
    static class Native
    {
        const string Dll = "rtlsdr.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern uint rtlsdr_get_device_count();

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        public static extern int rtlsdr_get_device_usb_strings(uint index, StringBuilder manufact, StringBuilder product, StringBuilder serial);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int rtlsdr_open(out IntPtr dev, uint index);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int rtlsdr_close(IntPtr dev);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int rtlsdr_read_eeprom(IntPtr dev, byte[] data, byte offset, ushort len);

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        public static extern int rtlsdr_write_eeprom(IntPtr dev, byte[] data, byte offset, ushort len);
    }

    class RtlException : Exception
    {
        public RtlException(string msg) : base(msg) { }
    }

    // ------------------------------------------------------------------ open device wrapper
    class RtlDevice : IDisposable
    {
        IntPtr handle;

        RtlDevice(IntPtr h) { handle = h; }

        public static RtlDevice Open(uint index)
        {
            IntPtr h;
            int r = Native.rtlsdr_open(out h, index);
            if (r < 0 || h == IntPtr.Zero)
                throw new RtlException(DescribeOpenError(r));
            return new RtlDevice(h);
        }

        static string DescribeOpenError(int r)
        {
            string hint;
            switch (r)
            {
                case -3: hint = "access denied"; break;
                case -4: hint = "device was unplugged"; break;
                case -5: hint = "device not found"; break;
                case -6: hint = "device is busy - another program has it open"; break;
                case -12: hint = "not supported - the dongle is probably not on the WinUSB driver (use Zadig)"; break;
                default: hint = "error"; break;
            }
            return string.Format("Could not open the dongle (code {0}: {1}).\r\n\r\n" +
                "Close anything that uses it (SDR#, SDRTrunk, rtl_tcp, dump1090, SDR monitors...) " +
                "and make sure it uses the WinUSB driver.", r, hint);
        }

        public byte[] ReadEeprom()
        {
            byte[] buf = new byte[Eeprom.Size];
            int r = Native.rtlsdr_read_eeprom(handle, buf, 0, (ushort)Eeprom.Size);
            if (r == -3) throw new RtlException("This dongle has no EEPROM (or it did not answer). Its serial cannot be changed.");
            if (r < 0) throw new RtlException(string.Format("EEPROM read failed (code {0}).", r));
            return buf;
        }

        public void WriteEeprom(byte[] data)
        {
            if (data.Length != Eeprom.Size) throw new ArgumentException("EEPROM image must be 256 bytes");
            // librtlsdr only writes the bytes that differ from what is already stored.
            int r = Native.rtlsdr_write_eeprom(handle, data, 0, (ushort)Eeprom.Size);
            if (r < 0) throw new RtlException(string.Format("EEPROM write failed (code {0}).", r));
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero) { Native.rtlsdr_close(handle); handle = IntPtr.Zero; }
        }
    }

    // ------------------------------------------------------------------ EEPROM layout (same as rtl_eeprom)
    // 0-1  0x28 0x32 signature        6   0xA5 = serial present
    // 2-3  VID (LE)  4-5 PID (LE)     7   config flags   8  0x02
    // 9..  USB string descriptors: manufacturer, product, serial  [len][0x03][c 0x00 c 0x00 ...]
    // strings must end at or before byte 78 (IR config starts there)
    class Eeprom
    {
        public const int Size = 256;
        public const int StrOffset = 0x09;
        public const int StrLimit = 78;

        public readonly byte[] Data;
        public bool HeaderValid;
        public bool StringsValid;
        public ushort Vid, Pid;
        public bool HaveSerial;
        public string Manufacturer = "";
        public string Product = "";
        public string Serial = "";

        public Eeprom(byte[] data)
        {
            if (data == null || data.Length != Size) throw new ArgumentException("EEPROM image must be 256 bytes");
            Data = (byte[])data.Clone();
            Parse();
        }

        void Parse()
        {
            HeaderValid = Data[0] == 0x28 && Data[1] == 0x32;
            Vid = (ushort)(Data[2] | (Data[3] << 8));
            Pid = (ushort)(Data[4] | (Data[5] << 8));
            HaveSerial = Data[6] == 0xA5;
            int pos = StrOffset;
            StringsValid = HeaderValid
                && ReadDescriptor(ref pos, out Manufacturer)
                && ReadDescriptor(ref pos, out Product)
                && ReadDescriptor(ref pos, out Serial);
            if (!StringsValid) { if (Manufacturer == null) Manufacturer = ""; if (Product == null) Product = ""; if (Serial == null) Serial = ""; }
        }

        bool ReadDescriptor(ref int pos, out string s)
        {
            s = "";
            if (pos + 2 > StrLimit) return false;
            int len = Data[pos];
            if (len < 2 || (len & 1) != 0 || pos + len > StrLimit || Data[pos + 1] != 0x03) return false;
            StringBuilder sb = new StringBuilder();
            for (int i = pos + 2; i < pos + len; i += 2) sb.Append((char)Data[i]);
            s = sb.ToString();
            pos += len;
            return true;
        }

        public static int MaxSerialLength(string manufacturer, string product)
        {
            int serialDataStart = StrOffset + (2 + manufacturer.Length * 2) + (2 + product.Length * 2) + 2;
            int max = (StrLimit - serialDataStart) / 2;
            return max < 0 ? 0 : max;
        }

        public static string ValidateText(string label, string s, bool allowEmpty)
        {
            if (!allowEmpty && s.Length == 0) return label + " cannot be empty.";
            foreach (char c in s)
                if (c < 0x20 || c > 0x7E) return label + " may only contain plain ASCII characters.";
            return null;
        }

        // Returns a new 256-byte image with the strings replaced; everything else is preserved.
        public byte[] BuildImage(string manufacturer, string product, string serial, bool initHeader)
        {
            string err = ValidateText("Manufacturer", manufacturer, true) ?? ValidateText("Product", product, true) ?? ValidateText("Serial", serial, false);
            if (err != null) throw new RtlException(err);
            if (serial.Length > MaxSerialLength(manufacturer, product))
                throw new RtlException(string.Format("Serial is too long. Max {0} characters with this manufacturer/product.", MaxSerialLength(manufacturer, product)));

            byte[] d = (byte[])Data.Clone();
            if (initHeader)
            {
                d[0] = 0x28; d[1] = 0x32;
                d[2] = 0xDA; d[3] = 0x0B;   // VID 0x0BDA (Realtek)
                d[4] = 0x38; d[5] = 0x28;   // PID 0x2838
                d[7] = 0x14;
                d[8] = 0x02;
                d[StrLimit] = 0x00;         // no IR config
            }
            d[6] = 0xA5;                    // serial present

            int pos = StrOffset;
            pos = WriteDescriptor(d, pos, manufacturer);
            pos = WriteDescriptor(d, pos, product);
            pos = WriteDescriptor(d, pos, serial);
            for (int i = pos; i < StrLimit; i++) d[i] = 0x00;
            return d;
        }

        static int WriteDescriptor(byte[] d, int pos, string s)
        {
            int len = 2 + s.Length * 2;
            if (pos + len > StrLimit) throw new RtlException("Strings do not fit in the EEPROM string area.");
            d[pos] = (byte)len;
            d[pos + 1] = 0x03;
            for (int i = 0; i < s.Length; i++)
            {
                d[pos + 2 + i * 2] = (byte)s[i];
                d[pos + 3 + i * 2] = 0x00;
            }
            return pos + len;
        }
    }

    class DeviceInfo
    {
        public uint Index;
        public string Manufacturer, Product, Serial;
    }

    // ------------------------------------------------------------------ main window
    class MainForm : Form
    {
        ListView lvDevices;
        TextBox tbManufacturer, tbProduct, tbSerial, tbLog;
        CheckBox chkAdvanced, chkInit;
        Label lblInfo, lblMax;
        Button btnRefresh, btnWrite, btnBackup, btnRestore, btnSuggest, btnOpenBackups;

        List<DeviceInfo> devices = new List<DeviceInfo>();
        Eeprom current;
        int currentIndex = -1;

        public MainForm()
        {
            Text = "RTL-SDR Serial Tool";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.Font;
            ClientSize = new Size(780, 620);
            MinimumSize = new Size(640, 520);
            StartPosition = FormStartPosition.CenterScreen;
            BuildUi();
            Shown += delegate { RefreshDevices(); };
        }

        void BuildUi()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.Padding = new Padding(8);
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
            Controls.Add(root);

            // device list
            lvDevices = new ListView();
            lvDevices.Dock = DockStyle.Fill;
            lvDevices.View = View.Details;
            lvDevices.FullRowSelect = true;
            lvDevices.HideSelection = false;
            lvDevices.MultiSelect = false;
            lvDevices.Columns.Add("#", 40);
            lvDevices.Columns.Add("Manufacturer", 150);
            lvDevices.Columns.Add("Product", 180);
            lvDevices.Columns.Add("Serial", 160);
            lvDevices.Columns.Add("Note", 180);
            lvDevices.SelectedIndexChanged += delegate { OnSelectionChanged(); };
            root.Controls.Add(lvDevices, 0, 0);

            // editor
            GroupBox grp = new GroupBox();
            grp.Text = "Selected dongle";
            grp.Dock = DockStyle.Fill;
            grp.AutoSize = true;
            grp.Padding = new Padding(8);
            root.Controls.Add(grp, 0, 1);

            TableLayoutPanel ed = new TableLayoutPanel();
            ed.Dock = DockStyle.Fill;
            ed.AutoSize = true;
            ed.ColumnCount = 3;
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            ed.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            grp.Controls.Add(ed);

            lblInfo = new Label();
            lblInfo.AutoSize = true;
            lblInfo.Text = "Select a dongle above.";
            lblInfo.Margin = new Padding(3, 3, 3, 8);
            ed.Controls.Add(lblInfo, 0, 0);
            ed.SetColumnSpan(lblInfo, 3);

            tbManufacturer = AddRow(ed, 1, "Manufacturer:");
            chkAdvanced = new CheckBox();
            chkAdvanced.Text = "Edit manufacturer / product";
            chkAdvanced.AutoSize = true;
            chkAdvanced.CheckedChanged += delegate { UpdateEditState(); };
            ed.Controls.Add(chkAdvanced, 2, 1);

            tbProduct = AddRow(ed, 2, "Product:");
            chkInit = new CheckBox();
            chkInit.Text = "Initialize blank/invalid EEPROM";
            chkInit.AutoSize = true;
            chkInit.Visible = false;
            ed.Controls.Add(chkInit, 2, 2);

            tbSerial = AddRow(ed, 3, "New serial:");
            tbSerial.Font = new Font("Consolas", 10f);
            tbSerial.TextChanged += delegate { UpdateMaxLabel(); };
            tbManufacturer.TextChanged += delegate { UpdateMaxLabel(); };
            tbProduct.TextChanged += delegate { UpdateMaxLabel(); };
            btnSuggest = new Button();
            btnSuggest.Text = "Suggest unique";
            btnSuggest.AutoSize = true;
            btnSuggest.Click += delegate { SuggestSerial(); };
            ed.Controls.Add(btnSuggest, 2, 3);

            lblMax = new Label();
            lblMax.AutoSize = true;
            lblMax.ForeColor = SystemColors.GrayText;
            ed.Controls.Add(lblMax, 1, 4);

            // buttons
            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Fill;
            buttons.AutoSize = true;
            buttons.Margin = new Padding(0, 6, 0, 6);
            root.Controls.Add(buttons, 0, 2);

            btnRefresh = MakeButton(buttons, "Refresh list", delegate { RefreshDevices(); });
            btnWrite = MakeButton(buttons, "Write serial", delegate { WriteSerial(); });
            btnWrite.Font = new Font(Font, FontStyle.Bold);
            btnBackup = MakeButton(buttons, "Back up EEPROM", delegate { BackupOnly(); });
            btnRestore = MakeButton(buttons, "Restore backup...", delegate { RestoreBackup(); });
            btnOpenBackups = MakeButton(buttons, "Open backup folder", delegate { System.Diagnostics.Process.Start("explorer.exe", "\"" + BackupDir() + "\""); });

            // log
            tbLog = new TextBox();
            tbLog.Dock = DockStyle.Fill;
            tbLog.Multiline = true;
            tbLog.ReadOnly = true;
            tbLog.ScrollBars = ScrollBars.Vertical;
            tbLog.Font = new Font("Consolas", 9f);
            tbLog.BackColor = SystemColors.Window;
            root.Controls.Add(tbLog, 0, 3);

            AcceptButton = btnWrite;
            SetEditorEnabled(false);
        }

        static TextBox AddRow(TableLayoutPanel t, int row, string label)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            t.Controls.Add(l, 0, row);
            TextBox tb = new TextBox();
            tb.Dock = DockStyle.Fill;
            t.Controls.Add(tb, 1, row);
            return tb;
        }

        static Button MakeButton(FlowLayoutPanel p, string text, EventHandler onClick)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.Padding = new Padding(6, 2, 6, 2);
            b.Click += onClick;
            p.Controls.Add(b);
            return b;
        }

        void Log(string fmt, params object[] args)
        {
            string line = DateTime.Now.ToString("HH:mm:ss") + "  " + (args.Length > 0 ? string.Format(fmt, args) : fmt);
            tbLog.AppendText(line + "\r\n");
        }

        // ---------------------------------------------------------------- device list
        void RefreshDevices()
        {
            lvDevices.Items.Clear();
            devices.Clear();
            current = null;
            currentIndex = -1;
            SetEditorEnabled(false);
            lblInfo.Text = "Select a dongle above.";

            uint count;
            try
            {
                count = Native.rtlsdr_get_device_count();
            }
            catch (DllNotFoundException)
            {
                Fail("rtlsdr.dll (or one of its dependencies such as libusb-1.0.dll) was not found.\r\n\r\n" +
                     "Copy rtlsdr.dll and libusb-1.0.dll from your SDR software (or the rtl-sdr-blog Windows release) " +
                     "into the same folder as this program:\r\n" + AppDomain.CurrentDomain.BaseDirectory);
                return;
            }
            catch (BadImageFormatException)
            {
                Fail(string.Format("The rtlsdr.dll next to this program is not {0}-bit. " +
                     "Delete it (the program has its own built-in copy) or replace it with a {0}-bit build.",
                     IntPtr.Size * 8));
                return;
            }

            Dictionary<string, int> serialCount = new Dictionary<string, int>();
            for (uint i = 0; i < count; i++)
            {
                StringBuilder m = new StringBuilder(256), p = new StringBuilder(256), s = new StringBuilder(256);
                DeviceInfo d = new DeviceInfo();
                d.Index = i;
                if (Native.rtlsdr_get_device_usb_strings(i, m, p, s) == 0)
                {
                    d.Manufacturer = m.ToString(); d.Product = p.ToString(); d.Serial = s.ToString();
                }
                else
                {
                    d.Manufacturer = "?"; d.Product = "(could not read - driver not WinUSB?)"; d.Serial = "";
                }
                devices.Add(d);
                int c;
                serialCount.TryGetValue(d.Serial, out c);
                serialCount[d.Serial] = c + 1;
            }

            foreach (DeviceInfo d in devices)
            {
                ListViewItem it = new ListViewItem(d.Index.ToString());
                it.SubItems.Add(d.Manufacturer);
                it.SubItems.Add(d.Product);
                it.SubItems.Add(d.Serial);
                string note = "";
                if (d.Serial.Length > 0 && serialCount[d.Serial] > 1)
                {
                    note = "DUPLICATE serial";
                    it.BackColor = Color.FromArgb(255, 236, 200);
                }
                it.SubItems.Add(note);
                it.Tag = d;
                lvDevices.Items.Add(it);
            }

            Log("Found {0} RTL-SDR device(s).", count);
            if (count == 0)
                lblInfo.Text = "No RTL-SDR dongles found. Plug one in, check the WinUSB driver (Zadig), then Refresh.";
            else if (count == 1)
                lvDevices.Items[0].Selected = true;
        }

        void OnSelectionChanged()
        {
            if (lvDevices.SelectedItems.Count == 0) return;
            DeviceInfo d = (DeviceInfo)lvDevices.SelectedItems[0].Tag;
            if ((int)d.Index == currentIndex && current != null) return;
            LoadDevice(d);
        }

        void LoadDevice(DeviceInfo d)
        {
            current = null;
            currentIndex = (int)d.Index;
            SetEditorEnabled(false);
            Cursor = Cursors.WaitCursor;
            try
            {
                using (RtlDevice dev = RtlDevice.Open(d.Index))
                    current = new Eeprom(dev.ReadEeprom());

                chkInit.Checked = false;
                chkInit.Visible = !current.StringsValid;
                if (current.StringsValid)
                {
                    tbManufacturer.Text = current.Manufacturer;
                    tbProduct.Text = current.Product;
                    tbSerial.Text = current.Serial;
                    lblInfo.Text = string.Format("Device #{0}   VID:PID {1:X4}:{2:X4}   EEPROM OK   Current serial: {3}",
                        d.Index, current.Vid, current.Pid, current.HaveSerial ? current.Serial : "(none)");
                    lblInfo.ForeColor = SystemColors.ControlText;
                }
                else
                {
                    tbManufacturer.Text = d.Manufacturer.Length > 0 && d.Manufacturer != "?" ? d.Manufacturer : "Realtek";
                    tbProduct.Text = d.Product.Length > 0 && !d.Product.StartsWith("(") ? d.Product : "RTL2838UHIDIR";
                    tbSerial.Text = d.Serial.Length > 0 ? d.Serial : "00000001";
                    lblInfo.Text = string.Format("Device #{0}: EEPROM content is blank or not in the standard RTL2832U format. " +
                        "Tick \"Initialize\" to write a fresh standard layout.", d.Index);
                    lblInfo.ForeColor = Color.DarkOrange;
                }
                SetEditorEnabled(true);
                Log("Device #{0}: read EEPROM ({1}).", d.Index, current.StringsValid ? "serial \"" + current.Serial + "\"" : "non-standard content");
            }
            catch (RtlException ex)
            {
                lblInfo.Text = "Device #" + d.Index + ": " + FirstLine(ex.Message);
                lblInfo.ForeColor = Color.Firebrick;
                Log("Device #{0}: {1}", d.Index, ex.Message.Replace("\r\n", " "));
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        static string FirstLine(string s)
        {
            int i = s.IndexOf('\r');
            return i < 0 ? s : s.Substring(0, i);
        }

        void SetEditorEnabled(bool on)
        {
            tbSerial.Enabled = on;
            btnSuggest.Enabled = on;
            btnWrite.Enabled = on;
            btnBackup.Enabled = on;
            btnRestore.Enabled = currentIndex >= 0;
            chkAdvanced.Enabled = on;
            chkInit.Enabled = on;
            UpdateEditState();
            UpdateMaxLabel();
        }

        void UpdateEditState()
        {
            bool edit = chkAdvanced.Checked && chkAdvanced.Enabled;
            tbManufacturer.ReadOnly = !edit;
            tbProduct.ReadOnly = !edit;
        }

        void UpdateMaxLabel()
        {
            if (current == null) { lblMax.Text = ""; return; }
            int max = Eeprom.MaxSerialLength(tbManufacturer.Text, tbProduct.Text);
            lblMax.Text = string.Format("{0} / {1} characters (ASCII; letters and digits recommended)", tbSerial.Text.Length, max);
            lblMax.ForeColor = tbSerial.Text.Length > max ? Color.Firebrick : SystemColors.GrayText;
        }

        HashSet<string> OtherSerials()
        {
            HashSet<string> set = new HashSet<string>();
            foreach (DeviceInfo d in devices)
                if ((int)d.Index != currentIndex) set.Add(d.Serial);
            return set;
        }

        void SuggestSerial()
        {
            HashSet<string> used = OtherSerials();
            if (current != null && current.StringsValid) used.Add(current.Serial);
            for (int n = 1; n < 100000000; n++)
            {
                string s = n.ToString("D8");
                if (!used.Contains(s)) { tbSerial.Text = s; return; }
            }
        }

        // ---------------------------------------------------------------- backups
        static string BackupDir()
        {
            string dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "eeprom-backups");
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".write-test");
                File.WriteAllText(probe, "");
                File.Delete(probe);
            }
            catch
            {
                dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RtlSerialTool", "eeprom-backups");
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        string SaveBackup(Eeprom e)
        {
            string tag = e.StringsValid && e.Serial.Length > 0 ? e.Serial : "unknown";
            foreach (char c in Path.GetInvalidFileNameChars()) tag = tag.Replace(c, '_');
            string file = Path.Combine(BackupDir(), string.Format("rtlsdr_{0}_{1:yyyyMMdd_HHmmss}.bin", tag, DateTime.Now));
            File.WriteAllBytes(file, e.Data);
            Log("Backup saved: {0}", file);
            return file;
        }

        void BackupOnly()
        {
            if (current == null) return;
            DeviceInfo d = devices[currentIndex];
            try
            {
                using (RtlDevice dev = RtlDevice.Open(d.Index))
                {
                    Eeprom fresh = new Eeprom(dev.ReadEeprom());
                    string f = SaveBackup(fresh);
                    MessageBox.Show(this, "EEPROM backed up to:\r\n" + f, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (Exception ex) { Fail(ex.Message); }
        }

        // ---------------------------------------------------------------- write / restore
        void WriteSerial()
        {
            if (current == null || currentIndex < 0) return;
            DeviceInfo d = devices[currentIndex];
            string man = tbManufacturer.Text, prod = tbProduct.Text, serial = tbSerial.Text.Trim();
            bool init = !current.StringsValid;

            if (init && !chkInit.Checked)
            {
                Fail("This dongle's EEPROM isn't in the standard format. Tick \"Initialize blank/invalid EEPROM\" " +
                     "to write a fresh layout (a backup is saved first), or pick another dongle.");
                return;
            }
            string err = Eeprom.ValidateText("Manufacturer", man, true) ?? Eeprom.ValidateText("Product", prod, true) ?? Eeprom.ValidateText("Serial", serial, false);
            if (err != null) { Fail(err); return; }
            int max = Eeprom.MaxSerialLength(man, prod);
            if (serial.Length > max) { Fail(string.Format("Serial is too long: {0} characters, max {1}.", serial.Length, max)); return; }

            if (!init && serial == current.Serial && man == current.Manufacturer && prod == current.Product)
            {
                MessageBox.Show(this, "Nothing to change - the dongle already has these values.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (OtherSerials().Contains(serial) &&
                MessageBox.Show(this, "Another connected dongle already uses serial \"" + serial + "\". Programs pick dongles by serial, " +
                    "so duplicates defeat the purpose.\r\n\r\nWrite it anyway?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return;

            string summary = string.Format("Write to device #{0}?\r\n\r\nSerial:  {1}  ->  {2}", d.Index, init ? "(invalid)" : current.Serial, serial);
            if (man != current.Manufacturer) summary += "\r\nManufacturer:  " + current.Manufacturer + "  ->  " + man;
            if (prod != current.Product) summary += "\r\nProduct:  " + current.Product + "  ->  " + prod;
            summary += "\r\n\r\nA backup of the current EEPROM is saved first. Don't unplug the dongle during the write.";
            if (MessageBox.Show(this, summary, Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;

            Cursor = Cursors.WaitCursor;
            try
            {
                using (RtlDevice dev = RtlDevice.Open(d.Index))
                {
                    Eeprom fresh = new Eeprom(dev.ReadEeprom());
                    SaveBackup(fresh);
                    byte[] image = fresh.BuildImage(man, prod, serial, init);
                    dev.WriteEeprom(image);
                    VerifyWrite(dev, image);
                }
                Log("Device #{0}: serial written and verified -> \"{1}\".", d.Index, serial);
                MessageBox.Show(this, "Done - serial \"" + serial + "\" written and verified.\r\n\r\n" +
                    "Unplug the dongle and plug it back in so Windows and your SDR software see the new serial.",
                    Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshDevices();
            }
            catch (Exception ex) { Fail(ex.Message); }
            finally { Cursor = Cursors.Default; }
        }

        void VerifyWrite(RtlDevice dev, byte[] expected)
        {
            byte[] back = dev.ReadEeprom();
            for (int i = 0; i < Eeprom.Size; i++)
                if (back[i] != expected[i])
                    throw new RtlException(string.Format("Verification failed at byte 0x{0:X2} (wrote 0x{1:X2}, read 0x{2:X2}). " +
                        "Some dongles have a write-protected EEPROM. A backup was saved; you can try Restore.", i, expected[i], back[i]));
        }

        void RestoreBackup()
        {
            if (currentIndex < 0) return;
            DeviceInfo d = devices[currentIndex];
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Title = "Choose an EEPROM backup (.bin, 256 bytes)";
            dlg.Filter = "EEPROM dumps (*.bin)|*.bin|All files (*.*)|*.*";
            dlg.InitialDirectory = BackupDir();
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                byte[] data = File.ReadAllBytes(dlg.FileName);
                if (data.Length != Eeprom.Size) { Fail("That file is " + data.Length + " bytes; an RTL-SDR EEPROM dump must be exactly 256 bytes."); return; }
                Eeprom img = new Eeprom(data);
                string desc = img.StringsValid
                    ? string.Format("{0} / {1} / serial {2}", img.Manufacturer, img.Product, img.Serial)
                    : "non-standard content (no valid RTL2832U header)";
                if (MessageBox.Show(this, string.Format("Write this backup to device #{0}?\r\n\r\n{1}\r\n\r\n{2}\r\n\r\nThe current EEPROM is backed up first.",
                        d.Index, Path.GetFileName(dlg.FileName), desc), Text, MessageBoxButtons.OKCancel,
                        img.StringsValid ? MessageBoxIcon.Question : MessageBoxIcon.Warning) != DialogResult.OK)
                    return;

                Cursor = Cursors.WaitCursor;
                using (RtlDevice dev = RtlDevice.Open(d.Index))
                {
                    SaveBackup(new Eeprom(dev.ReadEeprom()));
                    dev.WriteEeprom(img.Data);
                    VerifyWrite(dev, img.Data);
                }
                Log("Device #{0}: restored {1}.", d.Index, Path.GetFileName(dlg.FileName));
                MessageBox.Show(this, "Backup restored and verified. Unplug and replug the dongle.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                RefreshDevices();
            }
            catch (Exception ex) { Fail(ex.Message); }
            finally { Cursor = Cursors.Default; }
        }

        void Fail(string msg)
        {
            Log("ERROR: {0}", msg.Replace("\r\n", " "));
            MessageBox.Show(this, msg, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // Unpacks the embedded rtlsdr.dll matching the process bitness and loads it,
    // so the exe runs on its own. A rtlsdr.dll placed next to the exe takes priority.
    static class NativeLoader
    {
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr LoadLibrary(string path);

        public static void Load()
        {
            if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "rtlsdr.dll"))) return;

            string arch = IntPtr.Size == 8 ? "x64" : "x86";
            byte[] data;
            using (Stream s = typeof(NativeLoader).Assembly.GetManifestResourceStream("rtlsdr_" + arch + ".dll"))
            {
                if (s == null) return;
                data = new byte[s.Length];
                int read = 0;
                while (read < data.Length)
                {
                    int n = s.Read(data, read, data.Length - read);
                    if (n <= 0) break;
                    read += n;
                }
            }

            string hash;
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                hash = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "").Substring(0, 16);

            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "RtlSerialTool", "lib", arch + "-" + hash);
            string path = Path.Combine(dir, "rtlsdr.dll");
            try
            {
                Directory.CreateDirectory(dir);
                if (!File.Exists(path) || new FileInfo(path).Length != data.Length)
                    File.WriteAllBytes(path, data);
            }
            catch (IOException) { /* in use by another instance - it's already there */ }

            LoadLibrary(path); // DllImport("rtlsdr.dll") then binds to this loaded module
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            NativeLoader.Load();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
