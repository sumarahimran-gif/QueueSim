using System.Globalization;
namespace QueueSim;

public record FitResult(string Name, int N, double Mean, double Sd, double ChiSquare, double Critical,
    int[] Observed, double Expected, bool Exponential);
public record DataResult(List<DataRow> Rows, FitResult Arrival, FitResult Service, string Model);

public static class ExcelService
{
    // First sheet: row 1 headings "Arrival Time" (minutes), "Service Time", optional "Priority"
    public static DataResult Read(Stream file, int servers)
    {
        var cells = XlsxFile.ReadFirstSheet(file);      // row number -> (column letter -> value)
        if (!cells.TryGetValue(1, out var headings)) throw new ArgumentException("Row 1 is empty.");
        string Column(string name) => headings.FirstOrDefault(h => h.Value.Trim().ToLower() == name).Key;
        string a = Column("arrival time"), s = Column("service time"), p = Column("priority");
        if (a == null || s == null)
            throw new ArgumentException("Row 1 must have 'Arrival Time' and 'Service Time' headings.");

        var rows = new List<DataRow>();
        foreach (var (number, row) in cells.Where(r => r.Key > 1))
        {
            if (!row.TryGetValue(a, out var first) || first == "") continue;
            if (!Number(first, out double arrival) || !Number(row.GetValueOrDefault(s), out double service)
                || arrival < 0 || service <= 0)
                throw new ArgumentException($"Invalid value in Excel row {number}.");
            int priority = p != null && Number(row.GetValueOrDefault(p), out double value) ? (int)value : 1;
            rows.Add(new DataRow(arrival, service, Math.Max(1, priority)));
        }
        if (rows.Count < 30 || rows.Count > 5000) throw new ArgumentException("Need 30 to 5000 data rows.");
        rows = rows.OrderBy(r => r.Arrival).ToList();

        var gaps = rows.Skip(1).Select((r, i) => r.Arrival - rows[i].Arrival).ToArray();
        var fitA = Fit("Inter-arrival time", gaps);
        var fitS = Fit("Service time", rows.Select(r => r.Service).ToArray());
        string model = $"{(fitA.Exponential ? "M" : "G")}/{(fitS.Exponential ? "M" : "G")}/{servers}";
        return new DataResult(rows, fitA, fitS, model);
    }

    private static bool Number(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    // Chi-square goodness of fit for the exponential distribution, 6 equal-probability classes
    public static FitResult Fit(string name, double[] v)
    {
        double mean = v.Average();
        if (!(mean > 0)) throw new ArgumentException("Arrival times cannot all be the same.");
        double sd = Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Length - 1));
        const int k = 6;
        var observed = new int[k];
        foreach (var x in v)
        {
            int bin = 0;
            while (bin < k - 1 && x > -mean * Math.Log(1 - (bin + 1.0) / k)) bin++;
            observed[bin]++;
        }
        double expected = v.Length / (double)k;
        double chi = observed.Sum(o => (o - expected) * (o - expected) / expected);
        const double critical = 9.488;   // alpha = 0.05, df = 6 - 1 - 1 = 4
        return new FitResult(name, v.Length, mean, sd, chi, critical, observed, expected, chi <= critical);
    }

    public static byte[] Export(SimResult r)
    {
        var table = new List<object[]>
        {
            new object[] { "Customer", "Priority", "Arrival", "Service", "Start", "End", "Wait", "Turnaround", "Response" }
        };
        table.AddRange(r.Customers.Select(c => new object[]
            { c.Id, c.Priority, c.Arrival, c.Service, c.Start, c.End, c.Wait, c.Turnaround, c.Response }));
        var summary = new List<object[]>
        {
            new object[] { "Wq", r.Wq }, new object[] { "W", r.W }, new object[] { "Lq", r.Lq },
            new object[] { "L", r.L }, new object[] { "Utilisation", r.Utilisation },
            new object[] { "Probability of waiting", r.PWait }, new object[] { "Response time", r.Response }
        };
        return XlsxFile.Write(("Simulation", table), ("Performance", summary));
    }
}
