namespace QueueSim;

public record SimInput(Dist Arrival, Dist Service, int Servers, double[] Shares,
    string Discipline, int Customers, int Seed, List<DataRow> Data);
public record DataRow(double Arrival, double Service, int Priority);
public record Segment(int Customer, int Server, double From, double To, int Priority);
public record Customer(int Id, int Priority, double Arrival, double Service,
    double Start, double End, double Wait, double Turnaround, double Response);
public record ClassStats(int Priority, int Count, double Wq, double W);
public record SimResult(List<Customer> Customers, List<Segment> Gantt, double Wq, double W,
    double Lq, double L, double Utilisation, double PWait, double Response, List<ClassStats> Classes);

public static class Simulator
{
    private class Job
    {
        public int Id, Priority;
        public double Arrival, Service, Remaining, Start = -1, End;
    }

    public static double Sample(Dist d, Random r)
    {
        double U() => 1 - r.NextDouble();                 // in (0, 1]
        double Normal() => Math.Sqrt(-2 * Math.Log(U())) * Math.Cos(2 * Math.PI * U());
        switch (d.Type)
        {
            case "exponential": return -d.Mean * Math.Log(U());
            case "uniform": return d.Mean + d.Sd * Math.Sqrt(3) * (2 * r.NextDouble() - 1);
            case "normal": return Math.Max(0.01, d.Mean + d.Sd * Normal());
            default: return Gamma(Math.Pow(d.Mean / d.Sd, 2), r) * d.Sd * d.Sd / d.Mean;
        }

        double Gamma(double k, Random rng)                // Marsaglia-Tsang method
        {
            if (k < 1) return Gamma(k + 1, rng) * Math.Pow(U(), 1 / k);
            double a = k - 1.0 / 3, b = 1 / Math.Sqrt(9 * a);
            while (true)
            {
                double z = Normal(), v = Math.Pow(1 + b * z, 3);
                if (v > 0 && Math.Log(U()) < z * z / 2 + a - a * v + a * Math.Log(v)) return a * v;
            }
        }
    }

    private static List<Job> Generate(SimInput x)
    {
        if (x.Data is { Count: > 0 })
            return x.Data.OrderBy(d => d.Arrival).Select((d, i) => new Job
            { Id = i + 1, Arrival = d.Arrival, Service = d.Service, Priority = d.Priority }).ToList();

        x.Arrival.Check();
        x.Service.Check();
        if (x.Customers < 1 || x.Customers > 5000) throw new ArgumentException("Customers must be 1 to 5000.");
        var r = new Random(x.Seed);
        var jobs = new List<Job>();
        double time = 0;
        for (int i = 1; i <= x.Customers; i++)
        {
            time += Sample(x.Arrival, r);
            int priority = 1;
            if (x.Shares is { Length: > 1 })
            {
                double pick = r.NextDouble() * x.Shares.Sum(), sum = 0;
                for (priority = 1; priority < x.Shares.Length; priority++)
                {
                    sum += x.Shares[priority - 1];
                    if (pick < sum) break;
                }
            }
            jobs.Add(new Job { Id = i, Arrival = time, Service = Sample(x.Service, r), Priority = priority });
        }
        return jobs;
    }

    // Discrete event simulation. Events = next arrival or next service completion.
    // Discipline: "fcfs", "np" (non-preemptive priority) or "p" (preemptive). 1 = highest priority.
    public static SimResult Run(SimInput x)
    {
        int c = x.Servers;
        if (c < 1 || c > 50) throw new ArgumentException("Servers must be 1 to 50.");
        var jobs = Generate(x);
        foreach (var j in jobs) j.Remaining = j.Service;

        bool priority = x.Discipline != "fcfs";
        var queue = new List<Job>();
        var busy = new Job[c];
        var since = new double[c];
        var gantt = new List<Segment>();
        double now = 0;
        int next = 0, done = 0;

        int Rank(Job j) => priority ? j.Priority : 0;
        void Start(int s, Job j)
        {
            busy[s] = j;
            since[s] = now;
            if (j.Start < 0) j.Start = now;
        }
        void Stop(int s)
        {
            var j = busy[s];
            gantt.Add(new Segment(j.Id, s + 1, since[s], now, j.Priority));
            j.Remaining -= now - since[s];
            busy[s] = null;
        }

        while (done < jobs.Count)
        {
            double tArrival = next < jobs.Count ? jobs[next].Arrival : double.MaxValue;
            double tFinish = double.MaxValue;
            int server = -1;
            for (int s = 0; s < c; s++)
                if (busy[s] != null && since[s] + busy[s].Remaining < tFinish)
                {
                    tFinish = since[s] + busy[s].Remaining;
                    server = s;
                }

            if (tFinish <= tArrival)          // a service finishes
            {
                now = tFinish;
                busy[server].End = now;
                Stop(server);
                done++;
            }
            else                              // a customer arrives
            {
                now = tArrival;
                queue.Add(jobs[next++]);
            }

            // handle all arrivals of the same moment before choosing
            if (next < jobs.Count && jobs[next].Arrival <= now) continue;

            while (queue.Count > 0)
            {
                var best = queue.OrderBy(Rank).ThenBy(j => j.Arrival).First();
                int free = Array.IndexOf(busy, null);
                if (free < 0 && x.Discipline == "p")
                {
                    int low = Enumerable.Range(0, c)
                        .OrderByDescending(s => busy[s].Priority).ThenByDescending(s => busy[s].Arrival).First();
                    if (busy[low].Priority > best.Priority)
                    {
                        var interrupted = busy[low];
                        Stop(low);
                        queue.Add(interrupted);
                        free = low;
                    }
                }
                if (free < 0) break;
                queue.Remove(best);
                Start(free, best);
            }
        }

        var list = jobs.Select(j => new Customer(j.Id, j.Priority, j.Arrival, j.Service, j.Start, j.End,
            Math.Max(0, j.End - j.Arrival - j.Service), j.End - j.Arrival, j.Start - j.Arrival)).ToList();
        double total = list.Max(j => j.End);
        var classes = list.GroupBy(j => j.Priority).OrderBy(g => g.Key).Select(g =>
            new ClassStats(g.Key, g.Count(), g.Average(j => j.Wait), g.Average(j => j.Turnaround))).ToList();

        return new SimResult(list, gantt.OrderBy(g => g.From).ToList(),
            list.Average(j => j.Wait), list.Average(j => j.Turnaround),
            list.Sum(j => j.Wait) / total, list.Sum(j => j.Turnaround) / total,
            list.Sum(j => j.Service) / (c * total),
            list.Count(j => j.Response > 1e-9) / (double)list.Count,
            list.Average(j => j.Response), classes);
    }
}
