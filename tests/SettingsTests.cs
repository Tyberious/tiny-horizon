using System;
using System.Globalization;
using System.IO;
using System.Threading;

internal static class SettingsTests {
    static void Check(bool ok, string description) {
        if (!ok) throw new InvalidOperationException(description);
    }

    static void ValidateInput() {
        foreach (string serial in new[] { "ab:cd:ef:01:23:45", "ab-cd-ef-01-23-45", " abcdef012345 " })
            Check(LinkSettings.NormalizeSerial(serial) == "AB:CD:EF:01:23:45",
                  "Paired USB serial should be canonical");
        foreach (string invalid in new[] { "", "COM7", "AA:BB:CC", "GG:BB:CC:DD:EE:FF" })
            Check(LinkSettings.NormalizeSerial(invalid) == null, "Invalid serial accepted");

        Check(LinkSettings.ValidCoordinates("-90", "180"), "Valid boundary coordinates rejected");
        Check(LinkSettings.ValidCoordinates("90", "-180"), "Valid boundary coordinates rejected");
        foreach (string invalid in new[] { "", "NaN", "Infinity", "51,5", "-90.01", "91" })
            Check(!LinkSettings.ValidCoordinates(invalid, "0"), "Invalid latitude accepted");
        Check(!LinkSettings.ValidCoordinates("0", "180.01"), "Invalid longitude accepted");
        Check(!LinkSettings.ValidCoordinates("0", "-181"), "Invalid longitude accepted");
    }

    static void RoundTrip(string directory) {
        var fresh = LinkSettings.Load(directory);
        Check(String.IsNullOrEmpty(fresh.SerialNumber) && !fresh.WeatherEnabled &&
              fresh.LocationQuery == null, "First run should be unpaired with weather disabled");

        File.WriteAllText(Path.Combine(directory, "device.txt"), "AA:BB:CC:DD:EE:FF\r\n");
        File.WriteAllLines(Path.Combine(directory, "location.txt"), new[] { "1E-05", "-2E-05" });
        Check(LinkSettings.Load(directory).WeatherEnabled, "Legacy scientific notation disabled weather");
        File.WriteAllLines(Path.Combine(directory, "location.txt"), new[] { "51.5", "-0.125" });
        var old = LinkSettings.Load(directory);
        Check(old.SerialNumber == "AA:BB:CC:DD:EE:FF", "Legacy pairing was lost");
        Check(old.WeatherEnabled && old.LocationQuery == "latitude=51.5&longitude=-0.125",
              "Legacy location should produce an invariant forecast query");

        old.SerialNumber = "10:20:30:40:50:60";
        old.Place = "Z\u00fcrich";
        old.Latitude = "47.37";
        old.Longitude = "8.54";
        old.Save(directory);
        Check(File.Exists(Path.Combine(directory, "settings.json")), "Missing settings file");
        var updated = LinkSettings.Load(directory);
        Check(updated.SerialNumber == old.SerialNumber && updated.Place == old.Place &&
              updated.LocationQuery == "latitude=47.37&longitude=8.54",
              "Saved preferences should take precedence over old text files");

        updated.WeatherEnabled = false;
        updated.Save(directory);
        var disabled = LinkSettings.Load(directory);
        Check(!disabled.WeatherEnabled && disabled.LocationQuery == null &&
              disabled.SerialNumber == updated.SerialNumber, "Weather off should survive replacement");

        disabled.WeatherEnabled = true;
        disabled.Latitude = "91";
        try {
            disabled.Save(directory);
            throw new InvalidOperationException("Invalid location was saved");
        } catch (ArgumentException) {
            Check(!LinkSettings.Load(directory).WeatherEnabled, "Rejected save changed preferences");
        }
    }

    static int Main(string[] args) {
        try {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            ValidateInput();
            RoundTrip(args[0]);
            Console.WriteLine("Settings validation, locale, migration and persistence passed.");
            return 0;
        } catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
