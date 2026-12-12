using System;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class LinkSettings {
    public string SerialNumber {get; set;}
    public bool WeatherEnabled {get; set;}
    public string Latitude {get; set;}
    public string Longitude {get; set;}
    public string Place {get; set;}

    public static string NormalizeSerial(string value) {
        string text=(value ?? "").Trim().ToUpperInvariant().Replace('-',':');
        if(Regex.IsMatch(text,@"^[A-F0-9]{12}$"))
            text=Regex.Replace(text,"(..)(?=.)","$1:");
        return Regex.IsMatch(text,@"^([A-F0-9]{2}:){5}[A-F0-9]{2}$") ? text : null;
    }

    static bool InRange(string value,int max) {
        double number;
        const NumberStyles style=NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowExponent;
        return Double.TryParse((value ?? "").Trim(),style,CultureInfo.InvariantCulture,out number)
            && Math.Abs(number)<=max;
    }
    public static bool ValidCoordinates(string lat,string lon) {
        return InRange(lat,90) && InRange(lon,180);
    }
    [ScriptIgnore]
    public string LocationQuery {
        get {
            if(!WeatherEnabled || !ValidCoordinates(Latitude,Longitude)) return null;
            return String.Format(CultureInfo.InvariantCulture,"latitude={0}&longitude={1}",
                Double.Parse(Latitude,CultureInfo.InvariantCulture),Double.Parse(Longitude,CultureInfo.InvariantCulture));
        }
    }

    public static LinkSettings Load(string directory) {
        string path=Path.Combine(directory,"settings.json");
        LinkSettings config=new LinkSettings();
        if(File.Exists(path)) {
            config=new JavaScriptSerializer().Deserialize<LinkSettings>(File.ReadAllText(path));
            if(config==null) throw new InvalidDataException("Empty settings file.");
        } else {
            string device=Path.Combine(directory,"device.txt");
            string location=Path.Combine(directory,"location.txt");
            if(File.Exists(device)) config.SerialNumber=File.ReadAllText(device);
            if(File.Exists(location)) {
                string[] coordinates=File.ReadAllLines(location);
                if(coordinates.Length==2 && ValidCoordinates(coordinates[0],coordinates[1])) {
                    config.Latitude=coordinates[0].Trim();
                    config.Longitude=coordinates[1].Trim();
                    config.WeatherEnabled=true;
                }
            }
        }
        config.SerialNumber=NormalizeSerial(config.SerialNumber);
        return config;
    }

    public void Save(string directory) {
        string id=NormalizeSerial(SerialNumber);
        if(id==null) throw new ArgumentException("Select a display or enter its serial number.");
        if(WeatherEnabled && LocationQuery==null)
            throw new ArgumentException("Choose a location or check the coordinates.");
        SerialNumber=id;
        Directory.CreateDirectory(directory);
        string file=Path.Combine(directory,"settings.json");
        string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(temporary,new JavaScriptSerializer().Serialize(this));
            if(File.Exists(file)) File.Replace(temporary,file,null);
            else File.Move(temporary,file);
        } finally {
            if(File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
