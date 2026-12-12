// Exercise the real form using fictitious device and weather data, without saving.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Net;
using System.Windows.Forms;

internal class SettingsPreview {
    static void CheckTrack(CheckBox toggle) {
        var original=toggle.Size;
        bool state=toggle.Checked;
        foreach(int height in new[]{32,40,48,64}) {
            toggle.Size=new Size((int)Math.Round(54*height/32.0),height);
            foreach(bool value in new[]{false,true,false}) {
                toggle.Checked=value;
                int w=toggle.Width,h=toggle.Height,pad=h/8;
                using(var image=new Bitmap(w,h)) {
                    using(var g=Graphics.FromImage(image)) g.Clear(Color.Magenta);
                    toggle.DrawToBitmap(image,new Rectangle(0,0,w,h));
                    int bg=toggle.Parent.BackColor.ToArgb();
                    for(int y=0;y<h;y++) for(int x=0;x<w;x++)
                        if((x<pad-1 || x>=w-pad+1 || y<pad-1 || y>=h-pad+1) &&
                            image.GetPixel(x,y).ToArgb()!=bg)
                            throw new Exception("Unpainted switch margin");
                    int track=image.GetPixel(w/2,h/2).ToArgb();
                    int left=image.GetPixel(h/2,h/2).ToArgb();
                    int right=image.GetPixel(w-h/2,h/2).ToArgb();
                    if(track==bg || left==right || (value?left:right)!=track)
                        throw new Exception("Switch thumb did not move cleanly");
                }
            }
        }
        toggle.Size=original;
        toggle.Checked=state;
    }
    [STAThread] static int Main(string[] args) {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try { Run(args);return 0; }
        catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
    }
    static void Run(string[] args) {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Horizon.Active=new LinkSettings {SerialNumber="AA:BB:CC:DD:EE:FF",
            WeatherEnabled=true,Latitude="40.7128",Longitude="-74.006",Place="New York, New York, US"};
        Horizon.Status="Live on COM7 | Clock";
        Horizon.WeatherStatus="Updated 10:24 AM";
        LinkSettings saved=null;
        bool onLogin=false;
        Func<Dictionary<string,string>> devices=()=>new Dictionary<string,string>{{Horizon.Active.SerialNumber,"COM7"}};
        using(var window=new SettingsForm(delegate(LinkSettings next,bool startup) {saved=next;onLogin=startup;},devices)) {
            window.Opacity=0;
            window.ShowInTaskbar=false;
            window.Show();
            Application.DoEvents();
            var switches=window.Controls.OfType<CheckBox>().ToArray();
            if(switches.Length!=2) throw new Exception("Settings switches missing");
            var weather=switches.Single(c=>c.AccessibleName=="Enable weather");
            switches.Single(c=>c.AccessibleName=="Start at sign-in").Checked=true;
            weather.Checked=false;
            var search=window.Controls.OfType<Button>().Single(b=>b.Text=="Search");
            if(search.Enabled) throw new Exception("Search must be off");
            weather.Checked=true;
            if(!search.Enabled) throw new Exception("Search must be available");
            var save=window.Controls.OfType<Button>().Single(b=>b.Text=="Save changes");
            var inputs=window.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<Control>());
            var list=inputs.OfType<ComboBox>().Single();
            if(list.DropDownStyle!=ComboBoxStyle.DropDownList) throw new Exception("Editable display dropdown");
            var field=inputs.OfType<TextBox>().Single(b=>b.AccessibleName=="City or postal code");
            var latitude=inputs.OfType<TextBox>().Single(t=>t.AccessibleName=="Latitude");
            save.Focus();
            foreach(var toggle in switches) CheckTrack(toggle);
            using(var bitmap=new Bitmap(window.ClientSize.Width,window.ClientSize.Height)) {
                // Capture the client area alone, without a Windows title bar.
                window.FormBorderStyle=FormBorderStyle.None;
                window.ClientSize=bitmap.Size;
                Application.DoEvents();
                window.DrawToBitmap(bitmap,window.ClientRectangle);
                if(bitmap.GetPixel(445,52).ToArgb()==bitmap.GetPixel(0,222).ToArgb())
                    throw new Exception("Banner was not rendered");
                bitmap.Save(args[0],ImageFormat.Png);
            }
            if(args.Length>1 && args[1]=="--online") {
                ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
                latitude.Text="0";
                field.Text="10001";
                Console.WriteLine("Searching for sample postal code...");
                search.PerformClick();
                var start=DateTime.UtcNow;
                while(!search.Enabled && DateTime.UtcNow-start<TimeSpan.FromSeconds(20)) {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(20);
                }
                Console.WriteLine("Search returned {0} menu entries",window.Results.Items.Count);
                if(window.Results.Items.Count>0) {
                    window.Results.Items[0].PerformClick();
                    window.Results.Close();
                }
                if(latitude.Text=="0" || field.Text=="10001" || !field.Text.Contains(","))
                    throw new Exception("Result selection failed");
                Console.WriteLine("Requesting forecast for selection...");
                var test=new LinkSettings {WeatherEnabled=true,Latitude=latitude.Text,
                    Longitude=inputs.OfType<TextBox>().Single(t=>t.AccessibleName=="Longitude").Text};
                if(!Horizon.Fetch(test.LocationQuery).StartsWith("WX1 ")) throw new Exception("Forecast failed");
                Console.WriteLine("Live search, selection and forecast OK");
            }
            field.Text="Unconfirmed";
            save.PerformClick();
            if(saved!=null) throw new Exception("An unselected search changed saved settings");
            latitude.Text="96";
            save.PerformClick();
            if(saved!=null) throw new Exception("An invalid latitude was saved");
            latitude.Text="42";
            save.PerformClick();
            if(saved==null || saved.Latitude!="42" || saved.Place!="" || !onLogin ||
                saved.SerialNumber!=Horizon.Active.SerialNumber) throw new Exception("Manual edit did not save");
            if(window.IsDisposed || !window.Visible || !save.Text.Contains("Saved"))
                throw new Exception("Save should confirm without closing Settings");
            var manual=window.Controls.OfType<Button>().Single(b=>b.Text=="Enter serial manually");
            manual.PerformClick();
            var serial=inputs.OfType<TextBox>().Single(t=>t.AccessibleName=="Display serial number");
            if(!serial.Visible || list.Visible || serial.Text!=saved.SerialNumber)
                throw new Exception("Serial entry was not separated from display selection");
            serial.Text="10:20:30:40:50:60";
            if(save.Text!="Save changes") throw new Exception("Saved indicator did not clear on edit");
            save.PerformClick();
            if(saved.SerialNumber!=serial.Text) throw new Exception("Second save did not apply");
            manual.PerformClick();
            if(!list.Visible || serial.Visible) throw new Exception("Could not return to the display list");
        }
        using(var window=new SettingsForm(delegate { throw new Exception("Cancel attempted a save"); },devices)) {
            window.Opacity=0;
            window.ShowInTaskbar=false;
            window.Show();
            window.Controls.OfType<Button>().Single(b=>b.Text=="Cancel").PerformClick();
            if(!window.IsDisposed) throw new Exception("Cancel did not close the form");
        }
        Console.WriteLine("Settings controls and preview OK");
    }
}
