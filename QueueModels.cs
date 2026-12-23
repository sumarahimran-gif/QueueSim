namespace QueueSim;

// Times are in minutes. Mean and Sd describe one time (gap between arrivals, or service).
public record Dist(string Type, double Mean, double Sd)
{
    // Squared coefficient of variation = variance / mean^2
    public double Scv => Type == "exponential" ? 1.0 : Math.Pow(Sd / Mean, 2);
    public string Kendall => Type == "exponential" ? "M" : "G";

    public void Check()
    {
        if (Type is not ("exponential" or "uniform" or "normal" or "gamma"))
            throw new ArgumentException("Unknown distribution.");
        if (!(Mean > 0) || !double.IsFinite(Mean)) throw new ArgumentException("Mean must be positive.");
        if (Type != "exponential" && !(Sd > 0 && double.IsFinite(Sd)))
            throw new ArgumentException("Standard deviation must be positive.");
        if (Type == "uniform" && Sd * Math.Sqrt(3) > Mean)
            throw new ArgumentException("Uniform: SD is too large (it would give negative times).");
    }
}

public record ModelInput(Dist Arrival, Dist Service, int Servers, double[] Shares);
public record ClassResult(int Priority, double Lq, double Wq, double W, double L);
public record ModelResult(string Model, bool Exact, double Lambda, double Mu, double Rho,
    double? P0, double PWait, double Lq, double Wq, double W, double L, List<ClassResult> Classes);

public static class QueueModels
{
    // M/M/c : returns P0 (empty system) and Erlang C (probability of waiting)
    public static (double p0, double pWait) ErlangC(double lambda, double mu, int c)
    {
        double a = lambda / mu, rho = a / c, term = 1, sum = 0;
        for (int n = 0; n < c; n++)
        {
            sum += term;                 // a^n / n!
            term *= a / (n + 1);
        }
        double last = term / (1 - rho);  // a^c / (c! (1 - rho))
        double p0 = 1 / (sum + last);
        return (p0, last * p0);
    }

    public static ModelResult Solve(ModelInput x)
    {
        x.Arrival.Check();
        x.Service.Check();
        if (x.Servers < 1 || x.Servers > 50) throw new ArgumentException("Servers must be 1 to 50.");

        double lambda = 1 / x.Arrival.Mean, mu = 1 / x.Service.Mean;
        int c = x.Servers;
        double rho = lambda / (c * mu);
        if (rho >= 1)
            throw new ArgumentException($"Unstable system: utilisation = {rho:F2}. It must be below 1.");

        var (p0, pWait) = ErlangC(lambda, mu, c);
        double wqMMc = pWait / (c * mu - lambda);

        // Allen-Cunneen formula. It is exact for M/M/c and M/G/1 (Pollaczek-Khinchine).
        double wq = wqMMc * (x.Arrival.Scv + x.Service.Scv) / 2;

        string a = x.Arrival.Kendall, s = x.Service.Kendall;
        bool exact = a == "M" && (s == "M" || c == 1);
        string model = $"{a}/{s}/{c}";

        var classes = new List<ClassResult>();
        if (x.Shares is { Length: > 1 })
        {
            if (x.Shares.Any(p => !(p > 0))) throw new ArgumentException("Priority shares must be positive.");
            double total = x.Shares.Sum(), before = 0;
            for (int k = 0; k < x.Shares.Length; k++)
            {
                double share = x.Shares[k] / total;
                double after = before + share * rho;
                // Non-preemptive priority (Cobham formula)
                double wqk = wq * (1 - rho) / ((1 - before) * (1 - after));
                double lk = share * lambda;
                classes.Add(new ClassResult(k + 1, lk * wqk, wqk, wqk + 1 / mu, lk * (wqk + 1 / mu)));
                before = after;
            }
        }

        double W = wq + 1 / mu;
        return new ModelResult(model, exact, lambda, mu, rho,
            model.StartsWith("M/M") ? p0 : null, pWait, lambda * wq, wq, W, lambda * W, classes);
    }
}
