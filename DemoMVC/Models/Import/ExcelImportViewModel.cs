using Microsoft.AspNetCore.Http;

namespace DemoMVC.Models.Import;

public sealed class ExcelImportViewModel
{
    public string TableName { get; set; } = "Departments";
    public string Mode { get; set; } = "Append";
    public IFormFile? File { get; set; }
    public bool Confirmed { get; set; }
    public ExcelImportResultViewModel Result { get; set; } = new();
}

public sealed class ExcelImportResultViewModel
{
    public int RowsRead { get; set; }
    public int RowsImported { get; set; }
    public List<string> Errors { get; } = [];
}
