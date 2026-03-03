using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TestWebAPI.Data;
using TestWebAPI.DTOs;
using TestWebAPI.Models;

namespace TestWebAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
public class DataController : ControllerBase
{
    private readonly AppDbContext _db;

    public DataController(AppDbContext db)
    {
        _db = db;
    }

    // Метод 1 - загрузка CSV
    [HttpPost("upload")]
    public async Task<IActionResult> Upload(IFormFile file)
    {
        if (file == null || file.Length == 0)
            return BadRequest("Файл не передан.");

        var fileName = file.FileName;
        var rows = new List<(DateTime Date, double ExecutionTime, double Value)>();
        var minDate = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var now = DateTime.UtcNow;

        using var reader = new StreamReader(file.OpenReadStream());

        // Пропускаем заголовок
        var header = await reader.ReadLineAsync();
        if (header == null)
            return BadRequest("Файл пустой.");

        int lineNumber = 1;
        while (!reader.EndOfStream)
        {
            lineNumber++;
            var line = await reader.ReadLineAsync();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var parts = line.Split(';');
            if (parts.Length != 3)
                return BadRequest($"Строка {lineNumber}: неверный формат.");

            if (!DateTime.TryParse(parts[0].Trim(), null, System.Globalization.DateTimeStyles.RoundtripKind, out var date))
                return BadRequest($"Строка {lineNumber}: неверная дата '{parts[0]}'.");

            if (date.Kind != DateTimeKind.Utc)
                date = DateTime.SpecifyKind(date, DateTimeKind.Utc);

            if (date > now)
                return BadRequest($"Строка {lineNumber}: дата не может быть позже текущей.");
            if (date < minDate)
                return BadRequest($"Строка {lineNumber}: дата не может быть раньше 01.01.2000.");

            if (!double.TryParse(parts[1].Trim(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var execTime))
                return BadRequest($"Строка {lineNumber}: неверное время выполнения '{parts[1]}'.");

            if (execTime < 0)
                return BadRequest($"Строка {lineNumber}: время выполнения не может быть меньше 0.");

            if (!double.TryParse(parts[2].Trim(), System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
                return BadRequest($"Строка {lineNumber}: неверное значение показателя '{parts[2]}'.");

            if (value < 0)
                return BadRequest($"Строка {lineNumber}: значение показателя не может быть меньше 0.");

            rows.Add((date, execTime, value));
        }

        if (rows.Count < 1 || rows.Count > 10_000)
            return BadRequest($"Количество строк должно быть от 1 до 10 000. Получено: {rows.Count}.");

        // Транзакция
        await using var transaction = await _db.Database.BeginTransactionAsync();
        try
        {
            // Удаляем старые данные если файл уже существует
            var oldValues = _db.Values.Where(v => v.FileName == fileName);
            _db.Values.RemoveRange(oldValues);

            var oldResult = _db.Results.Where(r => r.FileName == fileName);
            _db.Results.RemoveRange(oldResult);

            await _db.SaveChangesAsync();

            // Вставляем новые записи
            var entries = rows.Select(r => new ValueEntry
            {
                FileName = fileName,
                Date = r.Date,
                ExecutionTime = r.ExecutionTime,
                Value = r.Value
            }).ToList();

            await _db.Values.AddRangeAsync(entries);

            // Считаем интегральные результаты
            var dates = rows.Select(r => r.Date).ToList();
            var values = rows.Select(r => r.Value).OrderBy(v => v).ToList();
            var execTimes = rows.Select(r => r.ExecutionTime).ToList();

            var medianValue = values.Count % 2 == 0
                ? (values[values.Count / 2 - 1] + values[values.Count / 2]) / 2.0
                : values[values.Count / 2];

            var result = new ResultEntry
            {
                FileName = fileName,
                TimeDeltaSeconds = (dates.Max() - dates.Min()).TotalSeconds,
                MinDate = dates.Min(),
                AvgExecutionTime = execTimes.Average(),
                AvgValue = values.Average(),
                MedianValue = medianValue,
                MaxValue = values.Max(),
                MinValue = values.Min()
            };

            await _db.Results.AddAsync(result);
            await _db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Ok(new { message = "Файл успешно обработан.", rowsImported = rows.Count });
        }
        catch (Exception ex)
        {
            await transaction.RollbackAsync();
            return StatusCode(500, $"Ошибка при сохранении: {ex.Message}");
        }
    }

    // Метод 2 - получение Results с фильтрами
    [HttpGet("results")]
    public async Task<IActionResult> GetResults([FromQuery] ResultFilterDto filter)
    {
        var query = _db.Results.AsQueryable();

        if (!string.IsNullOrEmpty(filter.FileName))
            query = query.Where(r => r.FileName == filter.FileName);

        if (filter.MinDate.HasValue)
            query = query.Where(r => r.MinDate >= filter.MinDate.Value);

        if (filter.MaxDate.HasValue)
            query = query.Where(r => r.MinDate <= filter.MaxDate.Value);

        if (filter.MinAvgValue.HasValue)
            query = query.Where(r => r.AvgValue >= filter.MinAvgValue.Value);

        if (filter.MaxAvgValue.HasValue)
            query = query.Where(r => r.AvgValue <= filter.MaxAvgValue.Value);

        if (filter.MinAvgExecutionTime.HasValue)
            query = query.Where(r => r.AvgExecutionTime >= filter.MinAvgExecutionTime.Value);

        if (filter.MaxAvgExecutionTime.HasValue)
            query = query.Where(r => r.AvgExecutionTime <= filter.MaxAvgExecutionTime.Value);

        var results = await query.ToListAsync();
        return Ok(results);
    }

    // Метод 3 - последние 10 значений по имени файла
    [HttpGet("values/{fileName}")]
    public async Task<IActionResult> GetLastValues(string fileName)
    {
        var values = await _db.Values
            .Where(v => v.FileName == fileName)
            .OrderByDescending(v => v.Date)
            .Take(10)
            .ToListAsync();

        return Ok(values);
    }
}