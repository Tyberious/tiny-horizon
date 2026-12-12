using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class SettingsForm : Form {
    static readonly Color Navy=Color.FromArgb(10,20,39);
    static readonly Color Field=Color.FromArgb(26,42,65);
    static readonly Color Border=Color.FromArgb(53,71,96);
    static readonly Color TextColor=Color.FromArgb(244,247,255);
    static readonly Color Soft=Color.FromArgb(172,190,212);
    static readonly Color Mint=Color.FromArgb(91,234,206);
    static readonly Color Peach=Color.FromArgb(255,190,139);
    readonly Label connection, dot, weatherStatus, note, displayHint;
    readonly ComboBox serial;
    readonly TextBox manualSerial, city, lat, lon;
    internal readonly ContextMenuStrip Results=new ContextMenuStrip();
    readonly Switch weather, startup;
    readonly Button search, save, cancel, scan, manual;
    readonly Panel banner;
    readonly Action<LinkSettings,bool> apply;
    readonly Func<Dictionary<string,string>> listDisplays;
    readonly Font regular=new Font("Segoe UI",10);
    readonly Font bold=new Font("Segoe UI Semibold",10);
    readonly Font heading=new Font("Segoe UI Semibold",13);
    readonly Font title=new Font("Segoe UI Semibold",21);
    readonly Font hint=new Font("Segoe UI",9.5f);
    string place="";
    bool filling,searching,manualMode;
    int searchVersion;

    // Keep keyboard support, a focus indicator and the CheckBox accessibility role.
    sealed class Switch : CheckBox {
        public Switch() {
            Cursor=Cursors.Hand;
            AutoSize=false;
            BackColor=Navy;
            UseVisualStyleBackColor=false;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Opaque,true);
        }
        protected override void OnCheckedChanged(EventArgs e) {
            base.OnCheckedChanged(e);
            // Both ends of the track change, beyond the standard checkbox glyph.
            Invalidate();
        }
        static GraphicsPath Capsule(RectangleF bounds) {
            var path=new GraphicsPath();
            float d=bounds.Height;
            path.AddArc(bounds.Left,bounds.Top,d,d,90,180);
            path.AddArc(bounds.Right-d,bounds.Top,d,d,270,180);
            path.CloseFigure();
            return path;
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.PixelOffsetMode=PixelOffsetMode.Half;
            float scale=ClientSize.Height/32f;
            float margin=(float)Math.Round(4*scale);
            var bounds=new RectangleF(margin,margin,ClientSize.Width-2*margin,ClientSize.Height-2*margin);
            if(bounds.Height<=0 || bounds.Width<bounds.Height) return;
            // Fill one outline so antialiasing never overlaps at the joins.
            using(var shape=Capsule(bounds))
            using(var track=new SolidBrush(Checked?Mint:Border))
            using(var thumb=new SolidBrush(Checked?Navy:TextColor)) {
                g.FillPath(track,shape);
                float inset=3*scale;
                float diameter=bounds.Height-2*inset;
                float left=Checked?bounds.Right-diameter-inset:bounds.Left+inset;
                g.FillEllipse(thumb,left,bounds.Top+inset,diameter,diameter);
            }
            if(Focused && ShowFocusCues) {
                bounds.Inflate(2.5f*scale,2.5f*scale);
                using(var ring=Capsule(bounds))
                using(var pen=new Pen(TextColor,scale)) g.DrawPath(pen,ring);
            }
        }
    }

    T Add<T>(T control,int x,int y,int w,int h,Control parent=null) where T:Control {
        control.SetBounds(x,y,w,h);
        (parent??this).Controls.Add(control);
        return control;
    }
    Label Caption(string text,int x,int y,int w,Font font,Color color,Control parent=null) {
        return Add(new Label {Text=text,Font=font,ForeColor=color,BackColor=Color.Transparent,
            AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false},
            x,y,w,font.Height+7,parent);
    }
    Button ActionButton(string text,int x,int y,int w,bool primary=false) {
        var b=new Button {Text=text,Font=bold,FlatStyle=FlatStyle.Flat,BackColor=primary?Mint:Field,
            ForeColor=primary?Navy:TextColor,Cursor=Cursors.Hand,UseVisualStyleBackColor=false};
        b.FlatAppearance.BorderSize=0;
        b.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(139,250,225):Border;
        return Add(b,x,y,w,38);
    }
    T Input<T>(T control,string name,int x,int y,int width) where T:Control {
        var box=Add(new Panel {BackColor=Field},x,y,width,38);
        control.AccessibleName=name;
        control.BackColor=Field;control.ForeColor=TextColor;control.Font=regular;
        Add(control,11,7,width-22,24,box);
        box.Paint+=delegate(object sender,PaintEventArgs e) {
            using(var pen=new Pen(box.ContainsFocus?Mint:Border))
                e.Graphics.DrawRectangle(pen,0,0,box.Width-1,box.Height-1);
        };
        control.Enter+=delegate {box.Invalidate();};
        control.Leave+=delegate {box.Invalidate();};
        box.Click+=delegate {control.Focus();};
        return control;
    }
    ComboBox DisplayList() {
        var list=new ComboBox {FlatStyle=FlatStyle.Flat,MaxDropDownItems=7,
            DropDownStyle=ComboBoxStyle.DropDownList,DrawMode=DrawMode.OwnerDrawFixed,
            ItemHeight=regular.Height+3};
        list.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
            bool highlight=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
            using(var brush=new SolidBrush(highlight?Border:Field)) e.Graphics.FillRectangle(brush,e.Bounds);
            string text=e.Index<0?"Select a display":list.Items[e.Index].ToString();
            TextRenderer.DrawText(e.Graphics,text,regular,e.Bounds,e.Index<0?Soft:TextColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        };
        return Input(list,"USB display",28,208,466);
    }
    void Divider(int y) {Add(new Panel {BackColor=Field},28,y,584,1);}
    void Inform(string message,bool error=false) {
        note.ForeColor=error?Peach:Soft;
        note.Text=message;
    }

    public SettingsForm(Action<LinkSettings,bool> apply,Func<Dictionary<string,string>> listDisplays=null) {
        this.apply=apply;
        this.listDisplays=listDisplays??Horizon.Displays;
        SuspendLayout();
        Text="Tiny Horizon Link  -  Settings";
        Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        BackColor=Navy;ForeColor=TextColor;Font=regular;
        FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        AutoScaleDimensions=new SizeF(96,96);
        AutoScaleMode=AutoScaleMode.Dpi;
        ClientSize=new Size(640,608);
        AutoScroll=true;
        banner=Add(new Panel {BackgroundImageLayout=ImageLayout.Stretch},0,0,640,128);
        using(var stream=typeof(SettingsForm).Assembly.GetManifestResourceStream("landscape.png"))
        using(var source=Image.FromStream(stream)) banner.BackgroundImage=new Bitmap(source);
        Caption("Tiny Horizon Link",24,28,305,title,TextColor,banner);
        dot=Caption("\u25cf",28,73,18,bold,Mint,banner);
        connection=Caption("",47,73,300,regular,TextColor,banner);

        Caption("USB display",27,145,200,heading,TextColor);
        displayHint=Caption("Choose a connected display.",29,175,385,hint,Soft);
        manual=ActionButton("Enter serial manually",415,172,202);
        manual.Height=28;
        manual.TextAlign=ContentAlignment.MiddleRight;
        manual.BackColor=Navy;manual.ForeColor=Mint;manual.Font=hint;
        serial=DisplayList();
        manualSerial=Input(new TextBox {BorderStyle=BorderStyle.None,MaxLength=17},"Display serial number",28,208,584);
        manualSerial.Parent.Visible=false;
        scan=ActionButton("Rescan",504,208,108);
        Divider(265);

        Caption("Weather",27,282,110,heading,TextColor).Click+=delegate {weather.Checked=!weather.Checked;};
        weatherStatus=Caption("",145,285,395,hint,Mint);
        weather=Add(new Switch {AccessibleName="Enable weather"},562,279,54,32);
        Caption("City or postal code",29,319,385,hint,Soft);
        city=Input(new TextBox {BorderStyle=BorderStyle.None,MaxLength=120},"City or postal code",28,346,466);
        Results.ShowImageMargin=false;
        Results.Font=regular;
        Results.RenderMode=ToolStripRenderMode.System;
        search=ActionButton("Search",504,346,108);
        Caption("Latitude",29,396,275,hint,Soft);
        Caption("Longitude",329,396,275,hint,Soft);
        lat=Input(new TextBox {BorderStyle=BorderStyle.None,MaxLength=24},"Latitude",28,423,284);
        lon=Input(new TextBox {BorderStyle=BorderStyle.None,MaxLength=24},"Longitude",328,423,284);
        note=Caption("",29,469,580,hint,Soft);
        Divider(505);

        startup=Add(new Switch {AccessibleName="Start at sign-in"},24,539,54,32);
        Caption("Start at sign-in",86,542,205,bold,TextColor).Click+=delegate {startup.Checked=!startup.Checked;};
        cancel=ActionButton("Cancel",350,537,106);
        save=ActionButton("Save changes",467,537,145,true);
        CancelButton=cancel;
        AcceptButton=save;
        cancel.Click+=delegate {Close();};
        save.Click+=delegate {SaveChanges();};

        var current=Horizon.Active;
        city.Text=place=current.Place??"";
        lat.Text=current.Latitude??"";lon.Text=current.Longitude??"";
        weather.Checked=current.WeatherEnabled;
        startup.Checked=Horizon.StartAtLogin;
        weather.CheckedChanged+=delegate {ToggleWeather();};
        scan.Click+=delegate {Scan(SerialInput());};
        manual.Click+=delegate {SetManualMode(!manualMode);};
        city.TextChanged+=delegate {
            if(!filling) {
                if(city.Text.Trim()!=place) Inform("Search and select a result, or enter coordinates below.");
                else Hint();
            }
        };
        city.KeyDown+=delegate(object sender,KeyEventArgs e) {
            if(e.KeyCode==Keys.Enter && city.Text.Trim()!=place) {
                e.SuppressKeyPress=true;
                search.PerformClick();
            }
        };
        search.Click+=delegate {FindLocation();};
        lat.TextChanged+=ManualEdit;
        lon.TextChanged+=ManualEdit;
        ToggleWeather();
        Scan(current.SerialNumber);
        serial.SelectedIndexChanged+=Edited;
        foreach(Control input in new Control[]{manualSerial,city,lat,lon}) input.TextChanged+=Edited;
        weather.CheckedChanged+=Edited;
        startup.CheckedChanged+=Edited;
        UpdateStatus();
        ResumeLayout(true);
        if(Height>Screen.FromControl(this).WorkingArea.Height)
            Height=Screen.FromControl(this).WorkingArea.Height;
    }

    sealed class DisplayItem {
        public string Serial,Port;
        public override string ToString() {return Port+"    /    "+Serial;}
    }

    void Edited(object sender,EventArgs args) {
        save.Text="Save changes";
        cancel.Text="Cancel";
    }
    void SetManualMode(bool enabled) {
        string keep=SerialInput();
        manualMode=enabled;
        manualSerial.Parent.Visible=enabled;
        serial.Parent.Visible=scan.Visible=!enabled;
        manual.Text=enabled?"Choose from list":"Enter serial manually";
        if(enabled) {
            displayHint.Text="Enter the device MAC, such as AA:BB:CC:DD:EE:FF.";
            manualSerial.Text=keep;
            manualSerial.Focus();
            manualSerial.SelectAll();
        } else {
            Scan(keep);
            serial.Focus();
        }
    }
    void Scan(string keep) {
        string selected=LinkSettings.NormalizeSerial(keep);
        serial.Items.Clear();
        try {
            var displays=listDisplays();
            foreach(var device in displays) {
                var item=new DisplayItem {Serial=device.Key,Port=device.Value};
                serial.Items.Add(item);
                if(device.Key==selected || (displays.Count==1 && selected==null)) serial.SelectedItem=item;
            }
            displayHint.Text=displays.Count==0?"No display found. Connect USB and rescan.":"Choose a connected display.";
        } catch(Exception) {displayHint.Text="Could not list displays. Enter the serial manually.";}
        if(selected!=null && serial.SelectedIndex<0) {
            var offline=new DisplayItem {Serial=selected,Port="Offline"};
            serial.Items.Add(offline);
            serial.SelectedItem=offline;
        }
    }
    string SerialInput() {
        if(manualMode) return manualSerial.Text.Trim();
        var item=serial.SelectedItem as DisplayItem;
        return item==null?"":item.Serial;
    }

    void ManualEdit(object sender,EventArgs args) {
        if(filling) return;
        filling=true;
        city.Text=place="";
        filling=false;
        Hint();
    }
    void ToggleWeather() {
        searchVersion++;
        searching=false;
        search.Text="Search";
        city.Enabled=search.Enabled=lat.Enabled=lon.Enabled=weather.Checked;
        save.Enabled=true;
        Hint();
        UpdateStatus();
    }
    void Hint() {
        Inform(weather.Checked?"Search and forecast by Open-Meteo. You can also enter coordinates.":
            "The display keeps the last forecast for up to an hour.");
    }
    void Choose(Horizon.PlaceResult result) {
        filling=true;
        place=result.Name;
        city.Text=result.Name;
        lat.Text=result.Latitude;lon.Text=result.Longitude;
        filling=false;
        Hint();
    }

    async void FindLocation() {
        string query=city.Text.Trim();
        if(query.Length<2) {Inform("Enter at least two characters to search.",true);city.Focus();return;}
        int version=++searchVersion;
        searching=true;
        search.Enabled=save.Enabled=false;
        search.Text="Finding...";
        Inform("Searching Open-Meteo...");
        try {
            var matches=await Task.Run(()=>Horizon.Search(query));
            if(IsDisposed || version!=searchVersion || city.Text.Trim()!=query) return;
            for(int i=Results.Items.Count-1;i>=0;i--) Results.Items[i].Dispose();
            if(matches.Count==0) Inform("No matches. Try another spelling or enter coordinates.",true);
            else if(matches.Count==1) Choose(matches[0]);
            else {
                Inform("Choose your location from the list.");
                foreach(var match in matches) {
                    Results.Items.Add(match.Name.Replace("&","&&"),null,delegate {Choose(match);});
                }
                Results.Show(city.Parent,new Point(0,city.Parent.Height));
            }
        } catch(Exception) {
            if(!IsDisposed && version==searchVersion) Inform("Search unavailable. Try again or enter coordinates.",true);
        } finally {
            if(!IsDisposed && version==searchVersion) {
                searching=false;
                search.Enabled=save.Enabled=true;
                search.Text="Search";
            }
        }
    }

    void SaveChanges() {
        if(searching) return;
        string id=LinkSettings.NormalizeSerial(SerialInput());
        if(id==null) {
            Inform("Choose a USB display or enter a serial like AA:BB:CC:DD:EE:FF.",true);
            if(manualMode) manualSerial.Focus(); else serial.Focus();
            return;
        }
        if(weather.Checked && city.Text.Trim().Length>0 && city.Text.Trim()!=place) {
            Inform("Search for the city and choose a result before saving.",true);
            city.Focus();return;
        }
        if(weather.Checked && !LinkSettings.ValidCoordinates(lat.Text,lon.Text)) {
            Inform("Latitude must be -90 to 90 and longitude -180 to 180. Use a decimal point.",true);
            lat.Focus();return;
        }
        var next=new LinkSettings {SerialNumber=id,WeatherEnabled=weather.Checked,
            Latitude=lat.Text.Trim(),Longitude=lon.Text.Trim(),Place=city.Text.Trim().Length==0?"":place};
        try { apply(next,startup.Checked); }
        catch(Exception ex) {
            MessageBox.Show(this,ex.Message,"Could not save settings",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            return;
        }
        save.Text="\u2713  Saved";
        cancel.Text="Close";
        Hint();
        UpdateStatus();
    }

    internal void UpdateStatus() {
        string status=Horizon.Status;
        dot.ForeColor=status.StartsWith("Live on ")?Mint:Peach;
        connection.Text=status;
        weatherStatus.Text=weather.Checked ?
            (Horizon.Active.WeatherEnabled?Horizon.WeatherStatus:"Starts when saved"):"Off";
        weatherStatus.ForeColor=weather.Checked?Mint:Soft;
    }

    protected override void Dispose(bool disposing) {
        if(disposing && banner!=null) {
            Results.Dispose();
            if(banner.BackgroundImage!=null) banner.BackgroundImage.Dispose();
            regular.Dispose(); bold.Dispose(); heading.Dispose(); title.Dispose(); hint.Dispose();
        }
        base.Dispose(disposing);
    }
}
