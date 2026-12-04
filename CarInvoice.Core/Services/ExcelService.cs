using CarInvoice.Core.DTOs;
using CarInvoice.Core.Entities;
using CarInvoice.Core.Interfaces;
using ClosedXML.Excel;

namespace CarInvoice.Core.Services;

/// <summary>
/// ClosedXML-based Excel import/export with flexible English and Japanese column header mapping.
/// </summary>
public sealed class ExcelService : IExcelService
{
    private readonly IJapaneseTranslationService _translator;
    private readonly IChassisParserService _chassisParser;

    private static readonly Dictionary<string, string[]> HeaderAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["StockNumber"] = new[] { "Stock", "Stock No", "Stock Number", "Stock #", "ストック" },
        ["ChassisCode"] = new[] { "ChassisCode", "Chassis Code", "型式", "Model Code", "Code" },
        ["ChassisNumber"] = new[] { "ChassisNumber", "Chassis Number", "Chassis No", "Chassis", "車台番号", "Frame No", "VIN" },
        ["Make"] = new[] { "Make", "Maker", "メーカー", "Brand" },
        ["Model"] = new[] { "Model", "車名", "車種", "Model Name" },
        ["Year"] = new[] { "Year", "年式", "Model Year", "Manufacturing Year" },
        ["Mileage"] = new[] { "Mileage", "走行距離", "Odometer", "Odo", "KM", "Km" },
        ["Color"] = new[] { "Color", "Colour", "色", "Exterior Color", "外装色" },
        ["Price"] = new[] { "Price", "Sale Price", "C & F", "C&F", "FOB", "CIF", "価格", "売価", "Amount" },
        ["CustomerName"] = new[] { "Customer", "Customer Name", "Buyer", "お客様", "買主" },
        ["CustomerAddress"] = new[] { "Customer Address", "Buyer Address", "Address" },
        ["ConsigneeName"] = new[] { "Consignee", "Consignee Name" },
        ["ConsigneeAddress"] = new[] { "Consignee Address" },
        ["DestinationPort"] = new[] { "Port", "Destination Port", "Port of Discharge" },
        ["DestinationCountry"] = new[] { "Country", "Destination Country" },
        ["TradeTerm"] = new[] { "Trade Term", "Incoterm", "Term" },
        ["FuelType"] = new[] { "Fuel", "Fuel Type", "燃料" },
        ["Transmission"] = new[] { "Transmission", "シフト", "ミッション" },
        ["AuctionGrade"] = new[] { "Auction Grade", "Grade", "評価点" },
        ["HistoryNotes"] = new[] { "History", "Notes", "備考", "History Notes" },
        ["EngineCc"] = new[] { "Engine Cc", "CC", "排気量", "Engine" },
        ["EngineNumber"] = new[] { "Engine No", "Engine Number", "エンジン番号" },
        ["Doors"] = new[] { "Door", "Doors", "ドア" },
        ["Seats"] = new[] { "Seat", "Seats", "座席" },
        ["Condition"] = new[] { "Condition", "状態" },
        ["Steering"] = new[] { "Steering", "ハンドル" },
        ["BodyType"] = new[] { "Body", "Body Type", "ボディ" },
        ["UnladenWeightKg"] = new[] { "Unladen Weight", "Curb Weight", "車両重量", "Weight" },
        ["GradeTrim"] = new[] { "Grade Trim", "Trim", "グレード" },
    };

    public ExcelService(IJapaneseTranslationService translator, IChassisParserService chassisParser)
    {
        _translator = translator;
        _chassisParser = chassisParser;
    }

    /// <inheritdoc />
    public async Task<List<ExtractedVehicleFields>> ImportVehiclesAsync(string filePath, CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Excel file not found.", filePath);

        var results = new List<ExtractedVehicleFields>();
        using var workbook = new XLWorkbook(filePath);
        var sheet = workbook.Worksheets.First();
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidOperationException("Worksheet is empty.");
        var map = BuildColumnMap(headerRow);

        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            ct.ThrowIfCancellationRequested();
            var fields = new ExtractedVehicleFields
            {
                StockNumber = GetCell(row, map, "StockNumber"),
                ChassisCode = GetCell(row, map, "ChassisCode"),
                ChassisNumber = GetCell(row, map, "ChassisNumber"),
                Make = GetCell(row, map, "Make"),
                Model = GetCell(row, map, "Model"),
                Color = GetCell(row, map, "Color"),
                FuelType = GetCell(row, map, "FuelType"),
                Transmission = GetCell(row, map, "Transmission"),
                AuctionGrade = GetCell(row, map, "AuctionGrade"),
                CustomerName = GetCell(row, map, "CustomerName"),
                CustomerAddress = GetCell(row, map, "CustomerAddress"),
                ConsigneeName = GetCell(row, map, "ConsigneeName"),
                ConsigneeAddress = GetCell(row, map, "ConsigneeAddress"),
                DestinationPort = GetCell(row, map, "DestinationPort"),
                DestinationCountry = GetCell(row, map, "DestinationCountry"),
                TradeTerm = GetCell(row, map, "TradeTerm"),
                EngineNumber = GetCell(row, map, "EngineNumber"),
                Condition = GetCell(row, map, "Condition"),
                Steering = GetCell(row, map, "Steering"),
                BodyType = GetCell(row, map, "BodyType"),
                GradeTrim = GetCell(row, map, "GradeTrim"),
                JapaneseRemarks = GetCell(row, map, "HistoryNotes"),
            };

            if (int.TryParse(GetCell(row, map, "Year")?.Replace(",", ""), out var year))
                fields.Year = year;
            if (int.TryParse(GetCell(row, map, "Mileage")?.Replace(",", ""), out var mileage))
                fields.Mileage = mileage;
            if (decimal.TryParse(GetCell(row, map, "Price")?.Replace(",", ""), out var price))
                fields.Price = price;
            if (int.TryParse(GetCell(row, map, "EngineCc")?.Replace(",", ""), out var engineCc))
                fields.EngineCc = engineCc;
            if (int.TryParse(GetCell(row, map, "Doors")?.Replace(",", ""), out var doors))
                fields.Doors = doors;
            if (int.TryParse(GetCell(row, map, "Seats")?.Replace(",", ""), out var seats))
                fields.Seats = seats;
            if (int.TryParse(GetCell(row, map, "UnladenWeightKg")?.Replace(",", ""), out var uw))
                fields.UnladenWeightKg = uw;

            if (string.IsNullOrWhiteSpace(fields.ConsigneeName))
                fields.ConsigneeName = fields.CustomerName;
            if (string.IsNullOrWhiteSpace(fields.ConsigneeAddress))
                fields.ConsigneeAddress = fields.CustomerAddress;

            var chassisRaw = string.Join(" ", new[] { fields.ChassisCode, fields.ChassisNumber }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (!string.IsNullOrWhiteSpace(chassisRaw))
            {
                var parsed = await _chassisParser.ParseAsync(chassisRaw, ct);
                fields.ChassisCode = string.IsNullOrWhiteSpace(parsed.ChassisCode) ? fields.ChassisCode : parsed.ChassisCode;
                fields.ChassisNumber = string.IsNullOrWhiteSpace(parsed.ChassisNumber) ? fields.ChassisNumber : parsed.ChassisNumber;
                fields.Make ??= parsed.SuggestedMake;
                fields.Model ??= parsed.SuggestedModel;
                fields.FuelType ??= parsed.SuggestedFuelType;
                fields.EngineCc ??= parsed.SuggestedEngineCc;
                fields.BodyType ??= parsed.SuggestedBodyType;
                fields.Doors ??= parsed.SuggestedDoors;
                fields.Seats ??= parsed.SuggestedSeats;
                fields.EngineNumber ??= parsed.SuggestedEngineNumber;
            }

            if (!string.IsNullOrWhiteSpace(fields.Color))
                fields.Color = await _translator.TranslateAsync(fields.Color, false, ct);
            if (!string.IsNullOrWhiteSpace(fields.JapaneseRemarks))
                fields.TranslatedRemarks = await _translator.TranslateAsync(fields.JapaneseRemarks, true, ct);

            // Skip completely empty rows
            if (string.IsNullOrWhiteSpace(fields.ChassisNumber) && string.IsNullOrWhiteSpace(fields.Model) && fields.Price is null)
                continue;

            results.Add(fields);
        }

        return results;
    }

    /// <inheritdoc />
    public Task ExportInvoicesAsync(IEnumerable<Invoice> invoices, string filePath, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Invoices");
        var headers = new[]
        {
            "Invoice Number", "Invoice Date", "Port", "Country", "Customer", "Consignee",
            "Make", "Model", "Chassis Code", "Chassis Number", "Stock No", "Year", "Mileage",
            "Trade Term", "Price", "Total", "Currency", "Notes", "Doc Path"
        };
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];

        var row = 2;
        foreach (var inv in invoices)
        {
            ct.ThrowIfCancellationRequested();
            sheet.Cell(row, 1).Value = inv.InvoiceNumber;
            sheet.Cell(row, 2).Value = inv.InvoiceDate;
            sheet.Cell(row, 3).Value = inv.DestinationPort ?? string.Empty;
            sheet.Cell(row, 4).Value = inv.DestinationCountry ?? string.Empty;
            sheet.Cell(row, 5).Value = inv.Customer?.FullName ?? string.Empty;
            sheet.Cell(row, 6).Value = inv.ConsigneeName ?? inv.Customer?.FullName ?? string.Empty;
            sheet.Cell(row, 7).Value = inv.Vehicle?.Make ?? string.Empty;
            sheet.Cell(row, 8).Value = inv.Vehicle?.Model ?? string.Empty;
            sheet.Cell(row, 9).Value = inv.Vehicle?.ChassisCode ?? string.Empty;
            sheet.Cell(row, 10).Value = inv.Vehicle?.ChassisNumber ?? string.Empty;
            sheet.Cell(row, 11).Value = inv.Vehicle?.StockNumber ?? string.Empty;
            sheet.Cell(row, 12).Value = inv.Vehicle?.ManufacturingYear ?? 0;
            sheet.Cell(row, 13).Value = inv.Vehicle?.Mileage ?? 0;
            sheet.Cell(row, 14).Value = inv.TradeTerm;
            sheet.Cell(row, 15).Value = inv.PriceAmount > 0 ? inv.PriceAmount : inv.SalePrice;
            sheet.Cell(row, 16).Value = inv.TotalAmount;
            sheet.Cell(row, 17).Value = inv.Currency;
            sheet.Cell(row, 18).Value = inv.Notes ?? string.Empty;
            sheet.Cell(row, 19).Value = inv.GeneratedDocPath ?? string.Empty;
            row++;
        }

        StyleHeader(sheet, headers.Length);
        sheet.Columns().AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        workbook.SaveAs(filePath);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task ExportVehiclesAsync(IEnumerable<Vehicle> vehicles, string filePath, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Vehicles");
        var headers = new[]
        {
            "Stock No", "Chassis Code", "Chassis Number", "Make", "Model", "Year", "Engine Cc",
            "Color", "Fuel", "Mileage", "Unit", "Doors", "Seats", "Condition", "Steering",
            "Body", "Engine No", "Unladen Weight", "History", "Updated"
        };
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];

        var row = 2;
        foreach (var v in vehicles)
        {
            ct.ThrowIfCancellationRequested();
            sheet.Cell(row, 1).Value = v.StockNumber ?? string.Empty;
            sheet.Cell(row, 2).Value = v.ChassisCode;
            sheet.Cell(row, 3).Value = v.ChassisNumber;
            sheet.Cell(row, 4).Value = v.Make;
            sheet.Cell(row, 5).Value = v.Model;
            sheet.Cell(row, 6).Value = v.ManufacturingYear;
            sheet.Cell(row, 7).Value = v.EngineCapacityCc ?? 0;
            sheet.Cell(row, 8).Value = v.ExteriorColor ?? string.Empty;
            sheet.Cell(row, 9).Value = v.FuelType;
            sheet.Cell(row, 10).Value = v.Mileage;
            sheet.Cell(row, 11).Value = v.MileageUnit;
            sheet.Cell(row, 12).Value = v.Doors ?? 0;
            sheet.Cell(row, 13).Value = v.Seats ?? 0;
            sheet.Cell(row, 14).Value = v.Condition;
            sheet.Cell(row, 15).Value = v.Steering;
            sheet.Cell(row, 16).Value = v.BodyType ?? string.Empty;
            sheet.Cell(row, 17).Value = v.EngineNumber ?? string.Empty;
            sheet.Cell(row, 18).Value = v.UnladenWeightKg ?? 0;
            sheet.Cell(row, 19).Value = v.HistoryNotes ?? string.Empty;
            sheet.Cell(row, 20).Value = v.UpdatedAt;
            row++;
        }

        StyleHeader(sheet, headers.Length);
        sheet.Columns().AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        workbook.SaveAs(filePath);
        return Task.CompletedTask;
    }

    private static readonly string[] ChassisLookupHeaders =
    {
        "ChassisCode", "DefaultMake", "DefaultModel", "SerialPrefixOrRange", "DefaultEngineCc",
        "DefaultFuelType", "DefaultBodyType", "DefaultDoors", "DefaultSeats", "DefaultEngineNo", "Notes"
    };

    /// <inheritdoc />
    public Task ExportChassisLookupsAsync(IEnumerable<ChassisCodeLookup> rows, string filePath, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("ChassisLookups");
        for (var i = 0; i < ChassisLookupHeaders.Length; i++)
            sheet.Cell(1, i + 1).Value = ChassisLookupHeaders[i];

        var row = 2;
        foreach (var c in rows)
        {
            ct.ThrowIfCancellationRequested();
            sheet.Cell(row, 1).Value = c.ChassisCode;
            sheet.Cell(row, 2).Value = c.DefaultMake;
            sheet.Cell(row, 3).Value = c.DefaultModel;
            sheet.Cell(row, 4).Value = c.SerialPrefixOrRange ?? string.Empty;
            sheet.Cell(row, 5).Value = c.DefaultEngineCc ?? 0;
            sheet.Cell(row, 6).Value = c.DefaultFuelType;
            sheet.Cell(row, 7).Value = c.DefaultBodyType ?? string.Empty;
            sheet.Cell(row, 8).Value = c.DefaultDoors ?? 0;
            sheet.Cell(row, 9).Value = c.DefaultSeats ?? 0;
            sheet.Cell(row, 10).Value = c.DefaultEngineNumber ?? string.Empty;
            sheet.Cell(row, 11).Value = c.Notes ?? string.Empty;
            row++;
        }

        StyleHeader(sheet, ChassisLookupHeaders.Length);
        sheet.Columns().AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        workbook.SaveAs(filePath);
        return Task.CompletedTask;
    }

    private sealed record ChassisImportRow(
        int Row, string Code, string Make, string Model, string? Serial, string Label,
        int? Cc, int? Doors, int? Seats, string? Notes, string? Fuel, string? Body, string? EngineNo);

    /// <inheritdoc />
    public async Task<DictionaryImportResult> ImportChassisLookupsAsync(
        string filePath,
        IChassisLookupRepository repo,
        CancellationToken ct = default)
    {
        var result = new DictionaryImportResult();
        // Reading + validating the workbook is the slow part and touches no database: run it off the caller's
        // (UI) thread so the window stays responsive and Cancel can be clicked.
        var rows = await Task.Run(() => ParseChassisRows(filePath, result, ct), ct);
        ct.ThrowIfCancellationRequested();

        // One query for all existing rows instead of one per sheet row.
        var existingRows = await repo.GetAllAsync(ct);
        foreach (var r in rows)
        {
            ct.ThrowIfCancellationRequested();
            var existing = existingRows.FirstOrDefault(c =>
                c.ChassisCode == r.Code &&
                c.DefaultMake.Equals(r.Make, StringComparison.OrdinalIgnoreCase) &&
                c.DefaultModel.Equals(r.Model, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.SerialPrefixOrRange, r.Serial, StringComparison.OrdinalIgnoreCase));
            var isNew = existing is null;
            existing ??= new ChassisCodeLookup { ChassisCode = r.Code, DefaultMake = r.Make, DefaultModel = r.Model };

            existing.SerialPrefixOrRange = r.Serial;
            existing.Notes = r.Notes;
            if (r.Cc.HasValue) existing.DefaultEngineCc = r.Cc;
            existing.DefaultFuelType = r.Fuel ?? existing.DefaultFuelType;
            existing.DefaultBodyType = r.Body;
            if (r.Doors.HasValue) existing.DefaultDoors = r.Doors;
            if (r.Seats.HasValue) existing.DefaultSeats = r.Seats;
            existing.DefaultEngineNumber = r.EngineNo;

            // Values are set first, then the repository is told: Update() may copy onto an already-tracked instance.
            if (isNew)
            {
                await repo.AddAsync(existing, ct);
                result.Inserted++;
            }
            else
            {
                repo.Update(existing);
                result.Updated++;
                result.UpdatedExisting.Add(r.Label);
            }
        }

        return result;
    }

    private static List<ChassisImportRow> ParseChassisRows(string filePath, DictionaryImportResult result, CancellationToken ct)
    {
        using var workbook = new XLWorkbook(filePath);
        var sheet = workbook.Worksheets.First();
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidOperationException("Worksheet is empty.");
        var map = BuildExactHeaderMap(headerRow, ChassisLookupHeaders);
        if (!map.ContainsKey("ChassisCode") || !map.ContainsKey("DefaultMake") || !map.ContainsKey("DefaultModel"))
            throw new InvalidOperationException("Required columns: ChassisCode, DefaultMake, DefaultModel.");

        // Same identity as the unique index (ChassisCode, Make, Model, Serial) so a repeated key inside the file
        // is reported here instead of failing the whole save later.
        var rows = new List<ChassisImportRow>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var dataRows = 0;
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            ct.ThrowIfCancellationRequested();
            if (IsBlankRow(row, map)) continue;
            dataRows++;
            var n = row.RowNumber();

            var code = GetCell(row, map, "ChassisCode")?.ToUpperInvariant();
            var make = GetCell(row, map, "DefaultMake");
            var model = GetCell(row, map, "DefaultModel");
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(code)) missing.Add("ChassisCode");
            if (string.IsNullOrWhiteSpace(make)) missing.Add("DefaultMake");
            if (string.IsNullOrWhiteSpace(model)) missing.Add("DefaultModel");
            if (missing.Count > 0)
            {
                result.AddInvalid(n, "missing " + string.Join(", ", missing));
                continue;
            }

            var serial = GetCell(row, map, "SerialPrefixOrRange");
            var label = serial is null ? $"{code} {make} {model}" : $"{code} {make} {model} [{serial}]";
            var key = $"{code}|{make!.ToUpperInvariant()}|{model!.ToUpperInvariant()}|{serial?.ToUpperInvariant()}";
            if (seen.TryGetValue(key, out var firstRow))
            {
                result.AddDuplicate(n, firstRow, label);
                continue;
            }
            seen[key] = n;

            rows.Add(new ChassisImportRow(
                n, code!, make, model, serial, label,
                ParseIntCell(row, map, "DefaultEngineCc", result, allowThousands: true),
                ParseIntCell(row, map, "DefaultDoors", result),
                ParseIntCell(row, map, "DefaultSeats", result),
                GetCell(row, map, "Notes"),
                GetCell(row, map, "DefaultFuelType"),
                GetCell(row, map, "DefaultBodyType"),
                GetCell(row, map, "DefaultEngineNo")));
        }

        if (dataRows == 0)
            result.Issues.Add("The sheet has no data rows.");
        return rows;
    }

    /// <inheritdoc />
    public Task ExportGlossaryAsync(IEnumerable<JapaneseTermGlossary> rows, string filePath, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("Glossary");
        var headers = new[] { "JapaneseTerm", "EnglishTranslation", "Category" };
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];

        var row = 2;
        foreach (var g in rows)
        {
            ct.ThrowIfCancellationRequested();
            sheet.Cell(row, 1).Value = g.JapaneseTerm;
            sheet.Cell(row, 2).Value = g.EnglishTranslation;
            sheet.Cell(row, 3).Value = g.Category;
            row++;
        }

        StyleHeader(sheet, headers.Length);
        sheet.Columns().AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        workbook.SaveAs(filePath);
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task<DictionaryImportResult> ImportGlossaryAsync(
        string filePath,
        IGlossaryRepository repo,
        CancellationToken ct = default)
    {
        var result = new DictionaryImportResult();
        var rows = await Task.Run(() => ParseGlossaryRows(filePath, result, ct), ct);
        ct.ThrowIfCancellationRequested();

        // The unique index on JapaneseTerm is case-sensitive (binary), so is this lookup.
        var existingByTerm = new Dictionary<string, JapaneseTermGlossary>(StringComparer.Ordinal);
        foreach (var g in await repo.GetAllAsync(ct))
            existingByTerm.TryAdd(g.JapaneseTerm, g);

        foreach (var (_, jp, en, category) in rows)
        {
            ct.ThrowIfCancellationRequested();
            var isNew = !existingByTerm.TryGetValue(jp, out var existing);
            existing ??= new JapaneseTermGlossary { JapaneseTerm = jp };

            existing.EnglishTranslation = en;
            existing.Category = category ?? "Grade/Spec";

            if (isNew)
            {
                await repo.AddAsync(existing, ct);
                result.Inserted++;
            }
            else
            {
                repo.Update(existing);
                result.Updated++;
                result.UpdatedExisting.Add(jp);
            }
        }

        return result;
    }

    private static List<(int Row, string Japanese, string English, string? Category)> ParseGlossaryRows(
        string filePath, DictionaryImportResult result, CancellationToken ct)
    {
        using var workbook = new XLWorkbook(filePath);
        var sheet = workbook.Worksheets.First();
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidOperationException("Worksheet is empty.");
        var map = BuildExactHeaderMap(headerRow, new[] { "JapaneseTerm", "EnglishTranslation", "Category" });
        if (!map.ContainsKey("JapaneseTerm") || !map.ContainsKey("EnglishTranslation"))
            throw new InvalidOperationException("Required columns: JapaneseTerm, EnglishTranslation.");

        var rows = new List<(int, string, string, string?)>();
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        var dataRows = 0;
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            ct.ThrowIfCancellationRequested();
            if (IsBlankRow(row, map)) continue;
            dataRows++;
            var n = row.RowNumber();

            var jp = GetCell(row, map, "JapaneseTerm");
            var en = GetCell(row, map, "EnglishTranslation");
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(jp)) missing.Add("JapaneseTerm");
            if (string.IsNullOrWhiteSpace(en)) missing.Add("EnglishTranslation");
            if (missing.Count > 0)
            {
                result.AddInvalid(n, "missing " + string.Join(", ", missing));
                continue;
            }

            if (seen.TryGetValue(jp!, out var firstRow))
            {
                result.AddDuplicate(n, firstRow, jp!);
                continue;
            }
            seen[jp!] = n;
            rows.Add((n, jp!, en!, GetCell(row, map, "Category")));
        }

        if (dataRows == 0)
            result.Issues.Add("The sheet has no data rows.");
        return rows;
    }

    /// <inheritdoc />
    public Task ExportBankProfilesAsync(IEnumerable<BankProfile> rows, string filePath, CancellationToken ct = default)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("BankProfiles");
        var headers = new[]
        {
            "ProfileName", "IsDefault", "BankName", "AccountHolderName", "AccountNumber",
            "BranchName", "BranchCode", "BranchAddress", "SwiftCode",
            "IntermediaryBankName", "IntermediaryCountry", "IntermediaryBranch", "IntermediarySwiftCode"
        };
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];

        var row = 2;
        foreach (var b in rows)
        {
            ct.ThrowIfCancellationRequested();
            sheet.Cell(row, 1).Value = b.ProfileName;
            sheet.Cell(row, 2).Value = b.IsDefault;
            sheet.Cell(row, 3).Value = b.BankName;
            sheet.Cell(row, 4).Value = b.AccountHolderName;
            sheet.Cell(row, 5).Value = b.AccountNumber;
            sheet.Cell(row, 6).Value = b.BranchName;
            sheet.Cell(row, 7).Value = b.BranchCode;
            sheet.Cell(row, 8).Value = b.BranchAddress;
            sheet.Cell(row, 9).Value = b.SwiftCode;
            sheet.Cell(row, 10).Value = b.IntermediaryBankName ?? string.Empty;
            sheet.Cell(row, 11).Value = b.IntermediaryCountry ?? string.Empty;
            sheet.Cell(row, 12).Value = b.IntermediaryBranch ?? string.Empty;
            sheet.Cell(row, 13).Value = b.IntermediarySwiftCode ?? string.Empty;
            row++;
        }

        StyleHeader(sheet, headers.Length);
        sheet.Columns().AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        workbook.SaveAs(filePath);
        return Task.CompletedTask;
    }

    private static readonly string[] BankHeaders =
    {
        "ProfileName", "IsDefault", "BankName", "AccountHolderName", "AccountNumber",
        "BranchName", "BranchCode", "BranchAddress", "SwiftCode",
        "IntermediaryBankName", "IntermediaryCountry", "IntermediaryBranch", "IntermediarySwiftCode"
    };

    /// <inheritdoc />
    public async Task<DictionaryImportResult> ImportBankProfilesAsync(
        string filePath,
        IBankProfileRepository repo,
        CancellationToken ct = default)
    {
        var result = new DictionaryImportResult();
        var rows = await Task.Run(() => ParseBankRows(filePath, result, ct), ct);
        ct.ThrowIfCancellationRequested();

        var all = await repo.GetAllAsync(ct);
        foreach (var r in rows)
        {
            ct.ThrowIfCancellationRequested();
            var name = r["ProfileName"]!;
            var existing = all.FirstOrDefault(b => b.ProfileName.Equals(name, StringComparison.OrdinalIgnoreCase));
            var isNew = existing is null;
            existing ??= new BankProfile { ProfileName = name };

            existing.BankName = r["BankName"]!;
            existing.IsDefault = r["IsDefault"] == "1";
            existing.AccountHolderName = r["AccountHolderName"] ?? existing.AccountHolderName;
            existing.AccountNumber = r["AccountNumber"] ?? existing.AccountNumber;
            existing.BranchName = r["BranchName"] ?? existing.BranchName;
            existing.BranchCode = r["BranchCode"] ?? existing.BranchCode;
            existing.BranchAddress = r["BranchAddress"] ?? existing.BranchAddress;
            existing.SwiftCode = r["SwiftCode"] ?? existing.SwiftCode;
            existing.IntermediaryBankName = r["IntermediaryBankName"];
            existing.IntermediaryCountry = r["IntermediaryCountry"];
            existing.IntermediaryBranch = r["IntermediaryBranch"];
            existing.IntermediarySwiftCode = r["IntermediarySwiftCode"];

            if (isNew)
            {
                await repo.AddAsync(existing, ct);
                all.Add(existing);
                result.Inserted++;
            }
            else
            {
                repo.Update(existing);
                result.Updated++;
                result.UpdatedExisting.Add(name);
            }
        }

        return result;
    }

    /// <summary>Validated rows as header → value (IsDefault normalised to "1"/"0").</summary>
    private static List<Dictionary<string, string?>> ParseBankRows(string filePath, DictionaryImportResult result, CancellationToken ct)
    {
        using var workbook = new XLWorkbook(filePath);
        var sheet = workbook.Worksheets.First();
        var headerRow = sheet.FirstRowUsed() ?? throw new InvalidOperationException("Worksheet is empty.");
        var map = BuildExactHeaderMap(headerRow, BankHeaders);
        if (!map.ContainsKey("ProfileName") || !map.ContainsKey("BankName"))
            throw new InvalidOperationException("Required columns: ProfileName, BankName.");

        var rows = new List<Dictionary<string, string?>>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int? defaultRow = null;
        var dataRows = 0;
        foreach (var row in sheet.RowsUsed().Skip(1))
        {
            ct.ThrowIfCancellationRequested();
            if (IsBlankRow(row, map)) continue;
            dataRows++;
            var n = row.RowNumber();

            var name = GetCell(row, map, "ProfileName");
            var bank = GetCell(row, map, "BankName");
            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(name)) missing.Add("ProfileName");
            if (string.IsNullOrWhiteSpace(bank)) missing.Add("BankName");
            if (missing.Count > 0)
            {
                result.AddInvalid(n, "missing " + string.Join(", ", missing));
                continue;
            }

            if (seen.TryGetValue(name!, out var firstRow))
            {
                result.AddDuplicate(n, firstRow, name!);
                continue;
            }
            seen[name!] = n;

            var isDefault = ParseBool(GetCell(row, map, "IsDefault"));
            if (isDefault && defaultRow is not null)
            {
                result.AddWarning(n, $"\"{name}\" is also marked IsDefault (row {defaultRow} already is) — imported as non-default.");
                isDefault = false;
            }
            else if (isDefault)
            {
                defaultRow = n;
            }

            var values = new Dictionary<string, string?>(StringComparer.Ordinal);
            foreach (var h in BankHeaders)
                values[h] = GetCell(row, map, h);
            values["IsDefault"] = isDefault ? "1" : "0";
            rows.Add(values);
        }

        if (dataRows == 0)
            result.Issues.Add("The sheet has no data rows.");
        return rows;
    }

    /// <inheritdoc />
    public void WriteChassisLookupSampleTemplate(string filePath)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.Worksheets.Add("ChassisLookups");
        for (var i = 0; i < ChassisLookupHeaders.Length; i++)
            sheet.Cell(1, i + 1).Value = ChassisLookupHeaders[i];

        sheet.Cell(2, 1).Value = "KSP130";
        sheet.Cell(2, 2).Value = "TOYOTA";
        sheet.Cell(2, 3).Value = "VITZ";
        sheet.Cell(2, 5).Value = 1000;
        sheet.Cell(2, 6).Value = "PETROL";
        sheet.Cell(2, 7).Value = "HATCHBACK";
        sheet.Cell(2, 8).Value = 5;

        sheet.Cell(3, 1).Value = "KSP130";
        sheet.Cell(3, 2).Value = "TOYOTA";
        sheet.Cell(3, 3).Value = "PROBOX";
        sheet.Cell(3, 5).Value = 1300;
        sheet.Cell(3, 6).Value = "PETROL";
        sheet.Cell(3, 7).Value = "VAN";
        sheet.Cell(3, 8).Value = 5;

        StyleHeader(sheet, ChassisLookupHeaders.Length);
        sheet.Columns().AdjustToContents();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(filePath))!);
        workbook.SaveAs(filePath);
    }

    private static Dictionary<string, int> BuildColumnMap(IXLRow headerRow)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            var header = cell.GetString().Trim();
            foreach (var (field, aliases) in HeaderAliases)
            {
                if (aliases.Any(a => string.Equals(a, header, StringComparison.OrdinalIgnoreCase)))
                {
                    map[field] = cell.Address.ColumnNumber;
                    break;
                }
            }
        }
        return map;
    }

    private static Dictionary<string, int> BuildExactHeaderMap(IXLRow headerRow, IEnumerable<string> expected)
    {
        var set = new HashSet<string>(expected, StringComparer.OrdinalIgnoreCase);
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in headerRow.CellsUsed())
        {
            var header = cell.GetString().Trim();
            if (set.Contains(header))
                map[header] = cell.Address.ColumnNumber;
        }
        return map;
    }

    private static string? GetCell(IXLRow row, Dictionary<string, int> map, string field)
    {
        if (!map.TryGetValue(field, out var col)) return null;
        var value = row.Cell(col).GetFormattedString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>True when every mapped column of the row is empty (stray formatting, spacer rows).</summary>
    private static bool IsBlankRow(IXLRow row, Dictionary<string, int> map)
        => map.Keys.All(k => GetCell(row, map, k) is null);

    /// <summary>Reads an optional whole number; a non-numeric / negative value is reported and ignored.</summary>
    private static int? ParseIntCell(
        IXLRow row, Dictionary<string, int> map, string field, DictionaryImportResult result, bool allowThousands = false)
    {
        var raw = GetCell(row, map, field);
        if (raw is null) return null;
        var digits = allowThousands ? raw.Replace(",", "") : raw;
        if (int.TryParse(digits, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var value) && value >= 0)
            return value;

        result.AddWarning(row.RowNumber(), $"{field} \"{raw}\" is not a valid number — left unchanged.");
        return null;
    }

    private static bool ParseBool(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return value is "1" or "true" or "TRUE" or "yes" or "YES" or "Y";
    }

    private static void StyleHeader(IXLWorksheet sheet, int columnCount)
    {
        var range = sheet.Range(1, 1, 1, columnCount);
        range.Style.Font.Bold = true;
        range.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E79");
        range.Style.Font.FontColor = XLColor.White;
    }
}
