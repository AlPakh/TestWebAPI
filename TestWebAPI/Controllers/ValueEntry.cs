namespace TestWebAPI.Models;

public class ValueEntry
{
    public long Id { get; set; }
    public string FileName { get; set; } = null!;
    public DateTime Date { get; set; }
    public double ExecutionTime { get; set; }
    public double Value { get; set; }
}