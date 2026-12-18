using System.Runtime.InteropServices;
using System.Text.Json;
using Rnv.McpAgent.DiApi;
using Rnv.Sap.DiApi;

internal static class TaxCodeComTests
{
    public static int Run()
    {
        var failures = 0;
        Check("create persists key, scalar fields and positional lines", () =>
        {
            var company = new FakeCompany();
            var result = Apply(company, "create", """
                {"Name":"New tax","U_CST":{"$str":"01"},"EffectiveDate":{"$date":"2026-12-18"},
                 "Rate":12.5,"Mode":1,"Enabled":true,"Ignored":null,
                 "lines":[{"STACode":"ICMS","CST":"01","Rate":12.5},{"STACode":"IPI","CST":"02","Rate":5}]}
                """);
            Success(result, "created");
            Require(company.Stored["A"].Code == "A", "Create did not inject item.Code");
            Require(company.Stored["A"].Lines.Count == 2, "Positional create did not persist both lines");
            Require(company.Objects.Count == 2 && !ReferenceEquals(company.Objects[0], company.Objects[1]), "Verification must use a distinct object");
            var read = JsonSerializer.SerializeToElement(result.ReadBack);
            Require(read.GetProperty("Code").GetString() == "A", "Focused read-back must include Code");
            Require(!read.TryGetProperty("Ignored", out _), "Null/unrequested fields must not be dumped");
        });
        Check("update persists only requested fields and ignores null", () =>
        {
            var company = Seed();
            var result = Apply(company, "update", "{\"Name\":\"Changed\",\"Rate\":15,\"Ignored\":null}");
            Success(result, "updated");
            Require(company.Stored["A"].Name == "Changed" && company.Stored["A"].Rate == 15, "Update was not persisted");
            Require(company.Stored["A"].User["U_CST"]?.ToString() == "01", "Unrequested UDF changed");
        });
        Check("block sets exact Inactive=1", () =>
        {
            var company = Seed();
            Success(Apply(company, "block"), "blocked");
            Require(company.Stored["A"].Inactive == 1, "Block must write Inactive integer 1");
        });
        Check("unblock sets exact Inactive=0", () =>
        {
            var company = Seed(1);
            Success(Apply(company, "unblock"), "unblocked");
            Require(company.Stored["A"].Inactive == 0, "Unblock must write Inactive integer 0");
        });
        Check("accepted update without persistence fails fresh read-back", () =>
        {
            var company = Seed();
            company.DiscardWrites = true;
            var result = Apply(company, "update", "{\"Name\":\"Not persisted\"}");
            FailedVerification(result);
            Require(JsonSerializer.Serialize(result.Mismatches).Contains("Name"), "Missing persisted-field mismatch");
        });
        Check("accepted create missing from fresh object fails verification", () =>
        {
            var company = new FakeCompany { DiscardWrites = true };
            var result = Apply(company, "create", "{\"Name\":\"Not persisted\"}");
            FailedVerification(result);
            Require(result.Error is not null, "Missing fresh GetByKey failure detail");
        });
        Check("CST string 01 is not numerically equal to 1", () =>
        {
            var company = Seed();
            company.AfterWrite = row => row.Lines[0].CST = "1";
            var result = Apply(company, "update", "{\"lines\":[{\"lineIndex\":0,\"CST\":\"01\"}]}");
            FailedVerification(result);
            Require(JsonSerializer.Serialize(result.Mismatches).Contains("CST"), "CST mismatch was lost");
        });
        Check("UDF identifier preserves exact string semantics", () =>
        {
            var company = Seed();
            company.AfterWrite = row => row.User["U_CST"] = "1";
            FailedVerification(Apply(company, "update", "{\"U_CST\":{\"$str\":\"01\"}}"));
        });
        Check("duplicate create rejects without Add or Update", () =>
        {
            var company = Seed();
            Rejected(Apply(company, "create", "{\"Name\":\"Duplicate\"}"));
            Require(company.WriteCalls == 0 && company.Stored["A"].Name == "Original", "Duplicate create attempted a write");
        });
        Check("missing update rejects before Update", () =>
        {
            var company = new FakeCompany();
            Rejected(Apply(company, "update", "{\"Name\":\"Missing\"}"));
            Require(company.WriteCalls == 0, "Missing update attempted a write");
        });
        Check("known SAP rejection retains actual error code and message", () =>
        {
            var company = Seed();
            company.WriteReturn = -1;
            company.LastErrorCode = -5002;
            company.LastErrorMessage = "Fiscal setup rejected by SAP";
            var result = Apply(company, "update", "{\"Name\":\"Rejected\"}");
            Rejected(result);
            Require(result.ErrorCode == -5002 && result.Error?.Contains("Fiscal setup rejected by SAP") == true, "SAP error details replaced by generic return");
            Require(company.WriteCalls == 1 && company.Objects.Count == 1, "Known rejection must not retry or verify");
        });
        foreach (var action in new[] { "create", "update", "block", "unblock" })
        {
            Check(action + " thrown write is uncertain and never retried", () =>
            {
                var company = action == "create" ? new FakeCompany() : Seed(action == "unblock" ? 1 : 0);
                company.ThrowAfterWrite = true;
                var result = Apply(company, action, "{\"Name\":\"Possibly persisted\"}");
                Require(result.Status == "uncertain" && result.Committed is null && !result.Verified, "Thrown write was classified as known rejection/success");
                Require(company.WriteCalls == 1 && result.Error is not null, "Uncertain write must never be retried");
            });
        }
        Check("expired before preparation never starts", () =>
        {
            var company = Seed();
            var result = Apply(company, "update", "{\"Name\":\"Too late\"}", () => true);
            NotStarted(result);
            Require(company.WriteCalls == 0, "Expired request wrote to SAP");
        });
        Check("budget expires during preparation before Update", () =>
        {
            var company = Seed();
            var expired = false;
            company.AfterPreparation = () => expired = true;
            var result = Apply(company, "update", "{\"Name\":\"Too late\"}", () => expired);
            NotStarted(result);
            Require(company.WriteCalls == 0 && company.Stored["A"].Name == "Original", "No final stop check before Update");
        });
        Check("budget expires during preparation before Add", () =>
        {
            var company = new FakeCompany();
            var expired = false;
            company.AfterPreparation = () => expired = true;
            NotStarted(Apply(company, "create", "{\"Name\":\"Too late\"}", () => expired));
            Require(company.WriteCalls == 0 && company.Stored.Count == 0, "No final stop check before Add");
        });
        foreach (var action in new[] { "block", "unblock" })
        {
            Check(action + " no-op verifies with fresh object without Update", () =>
            {
                var company = Seed(action == "block" ? 1 : 0);
                Success(Apply(company, action), "unchanged", false);
                Require(company.WriteCalls == 0 && company.Objects.Count == 2, "No-op must read fresh and never write");
            });
        }
        Check("no-op stale cached lock state is not verified", () =>
        {
            var company = Seed(1);
            company.BeforeFreshLoad = () => company.Stored["A"].Inactive = 0;
            var result = Apply(company, "block");
            Require(!result.Verified && result.Committed == false && result.Status == "verification_failed", "Cached state was reported as verified no-op");
            Require(company.WriteCalls == 0, "No-op race must not trigger a hidden write");
        });
        Check("indexed partial update preserves other lines and count", () =>
        {
            var company = Seed();
            var result = Apply(company, "update", "{\"lines\":[{\"lineIndex\":1,\"CST\":\"03\",\"U_CST\":{\"$str\":\"03\"}}]}");
            Success(result, "updated");
            Require(company.Stored["A"].Lines.Count == 2 && company.Stored["A"].Lines[0].CST == "01" && company.Stored["A"].Lines[1].CST == "03", "Indexed update replaced or appended lines");
        });
        Check("indexed partial update detects lost untouched line via count", () =>
        {
            var company = Seed();
            company.AfterWrite = row => row.Lines.RemoveAt(1);
            var result = Apply(company, "update", "{\"lines\":[{\"lineIndex\":0,\"CST\":\"03\"}]}");
            FailedVerification(result);
            Require(JsonSerializer.Serialize(result.Mismatches).Contains("Count", StringComparison.OrdinalIgnoreCase), "Line count preservation not verified");
        });
        Check("create verifies persisted line count", () =>
        {
            var company = new FakeCompany();
            company.AfterWrite = row => row.Lines.RemoveAt(1);
            FailedVerification(Apply(company, "create", "{\"Name\":\"New\",\"lines\":[{\"CST\":\"01\"},{\"CST\":\"02\"}]}"));
        });
        Check("positional update verifies all supplied lines", () =>
        {
            var company = Seed();
            Success(Apply(company, "update", "{\"lines\":[{\"CST\":\"03\"},{\"CST\":\"04\"},{\"CST\":\"05\"}]}"), "updated");
            Require(company.Stored["A"].Lines.Count == 3 && company.Stored["A"].Lines[2].CST == "05", "Positional update did not persist third line");
        });
        Check("invalid line index rejects before write", () =>
        {
            var company = Seed();
            Rejected(Apply(company, "update", "{\"lines\":[{\"lineIndex\":2,\"CST\":\"03\"}]}"));
            Require(company.WriteCalls == 0, "Out-of-range selector was sent to Update");
        });
        Check("unknown field fails preparation as known rejection", () =>
        {
            var company = Seed();
            Rejected(Apply(company, "update", "{\"NoSuchProperty\":1}"));
            Require(company.WriteCalls == 0, "Unknown field reached Update");
        });
        Check("fresh Code mismatch fails verification", () =>
        {
            var company = Seed();
            company.AfterWrite = row => row.Code = "B";
            FailedVerification(Apply(company, "update", "{\"Name\":\"Changed\"}"));
        });
        Check("fresh UDF Item error is propagated, not silently null", () =>
        {
            var company = Seed();
            company.FailFreshUdf = true;
            var result = Apply(company, "update", "{\"U_CST\":\"02\"}");
            FailedVerification(result);
            Require(result.Error?.Contains("UDF access denied") == true, "Real UDF Item error was swallowed");
        });
        Check("fresh object acquisition error remains committed verification failure", () =>
        {
            var company = Seed();
            company.FailFreshAcquire = true;
            FailedVerification(Apply(company, "update", "{\"Name\":\"Changed\"}"));
            Require(company.Stored["A"].Name == "Changed", "Accepted write lost");
        });
        Check("string date-like identifier stays literal with $str", () =>
        {
            var company = Seed();
            Success(Apply(company, "update", "{\"U_CST\":{\"$str\":\"2026-12-18\"}}"), "updated");
            Require(company.Stored["A"].User["U_CST"] is string s && s == "2026-12-18", "$str was converted to date");
        });
        Console.WriteLine($"COM TOTAL failures={failures}");
        return failures;

        void Check(string name, Action test)
        {
            try { test(); Console.WriteLine("PASS COM " + name); }
            catch (Exception ex) { failures++; Console.WriteLine("FAIL COM " + name + ": " + ex.Message); }
        }
    }

    private static TaxCodeOutcome Apply(FakeCompany company, string action, string data = "{}", Func<bool>? stop = null)
    {
        using var doc = JsonDocument.Parse(action is "block" or "unblock" ? "{}" : data);
        return TaxCodeExecutor.Apply(company, action, new TaxCodeItem("A", doc.RootElement.Clone()), stop ?? (() => false));
    }

    private static void Success(TaxCodeOutcome result, string status, bool committed = true) =>
        Require(result.Code == "A" && result.Status == status && result.Committed == committed && result.Verified && result.Error is null,
            "Expected verified " + status + ", got " + JsonSerializer.Serialize(result));
    private static void FailedVerification(TaxCodeOutcome result) =>
        Require(result.Status == "verification_failed" && result.Committed == true && !result.Verified,
            "Expected committed verification failure, got " + JsonSerializer.Serialize(result));
    private static void Rejected(TaxCodeOutcome result) =>
        Require(result.Status == "rejected" && result.Committed == false && !result.Verified && result.Error is not null,
            "Expected pre-write/SAP rejection, got " + JsonSerializer.Serialize(result));
    private static void NotStarted(TaxCodeOutcome result) =>
        Require(result.Status == "not_started" && result.Committed == false && !result.Verified,
            "Expected not_started, got " + JsonSerializer.Serialize(result));
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }

    private static FakeCompany Seed(int inactive = 0)
    {
        var company = new FakeCompany();
        company.Stored["A"] = new FakeRow
        {
            Code = "A", Name = "Original", Inactive = inactive, Rate = 10,
            User = new() { ["U_CST"] = "01" },
            Lines = new()
            {
                new FakeLine { STACode = "ICMS", CST = "01", Rate = 10, User = new() { ["U_CST"] = "01" } },
                new FakeLine { STACode = "IPI", CST = "02", Rate = 5, User = new() { ["U_CST"] = "02" } }
            }
        };
        return company;
    }

    // Managed test doubles expose the SAP late-bound members. Stored rows and object buffers are
    // deliberately separate: an accepted-but-discarded write cannot pass via the mutated buffer.
    public sealed class FakeCompany
    {
        public Dictionary<string, FakeRow> Stored { get; } = new(StringComparer.Ordinal);
        public List<FakeTaxCode> Objects { get; } = new();
        public int WriteCalls { get; set; }
        public int WriteReturn { get; set; }
        public int LastErrorCode { get; set; }
        public string LastErrorMessage { get; set; } = "";
        public bool DiscardWrites { get; set; }
        public bool ThrowAfterWrite { get; set; }
        public bool FailFreshUdf { get; set; }
        public bool FailFreshAcquire { get; set; }
        public Action? AfterPreparation { get; set; }
        public Action<FakeRow>? AfterWrite { get; set; }
        public Action? BeforeFreshLoad { get; set; }
        public object GetBusinessObject(int objectType)
        {
            Require(objectType == 128, "Executor acquired a non-tax business object");
            if (Objects.Count > 0 && FailFreshAcquire) throw new COMException("Fresh acquisition failed", -7001);
            var obj = new FakeTaxCode(this, Objects.Count > 0);
            Objects.Add(obj);
            return obj;
        }
        public string GetLastErrorDescription() => LastErrorMessage;
        public int GetLastErrorCode() => LastErrorCode;
        public void GetLastError(ref int code, ref string text) { code = LastErrorCode; text = LastErrorMessage; }
    }

    public enum FakeMode { Off = 0, On = 1 }
    public sealed class FakeRow
    {
        public string Code { get; set; } = "";
        public string Name { get; set; } = "";
        public int Inactive { get; set; }
        public double Rate { get; set; }
        public DateTime EffectiveDate { get; set; }
        public FakeMode Mode { get; set; }
        public int Enabled { get; set; }
        public Dictionary<string, object?> User { get; set; } = new() { ["U_CST"] = "" };
        public List<FakeLine> Lines { get; set; } = new() { new FakeLine() };
        public FakeRow Copy() => new()
        {
            Code = Code, Name = Name, Inactive = Inactive, Rate = Rate, EffectiveDate = EffectiveDate,
            Mode = Mode, Enabled = Enabled, User = new(User), Lines = Lines.Select(l => l.Copy()).ToList()
        };
    }

    public sealed class FakeLine
    {
        public string STACode { get; set; } = "";
        public string CST { get; set; } = "";
        public double Rate { get; set; }
        public Dictionary<string, object?> User { get; set; } = new() { ["U_CST"] = "" };
        public FakeLine Copy() => new() { STACode = STACode, CST = CST, Rate = Rate, User = new(User) };
    }

    public sealed class FakeTaxCode
    {
        private readonly FakeCompany _company;
        private readonly bool _fresh;
        private FakeRow _row = new();
        public FakeTaxCode(FakeCompany company, bool fresh) { _company = company; _fresh = fresh; }
        public string Code { get => _row.Code; set => _row.Code = value; }
        public string Name { get => _row.Name; set { _row.Name = value; _company.AfterPreparation?.Invoke(); } }
        public int Inactive { get => _row.Inactive; set => _row.Inactive = value; }
        public double Rate { get => _row.Rate; set => _row.Rate = value; }
        public DateTime EffectiveDate { get => _row.EffectiveDate; set => _row.EffectiveDate = value; }
        public object Mode { get => _row.Mode; set => _row.Mode = (FakeMode)Convert.ToInt32(value); }
        public object Enabled { get => _row.Enabled; set => _row.Enabled = Convert.ToBoolean(value) ? 1 : 0; }
        public FakeUserFields UserFields => new(_row.User, _fresh && _company.FailFreshUdf);
        public FakeLines Lines => new(_row.Lines, _fresh && _company.FailFreshUdf);
        public bool GetByKey(string code)
        {
            if (_fresh) _company.BeforeFreshLoad?.Invoke();
            if (!_company.Stored.TryGetValue(code, out var row)) return false;
            _row = row.Copy();
            return true;
        }
        public int Add() => Write();
        public int Update() => Write();
        private int Write()
        {
            _company.WriteCalls++;
            if (_company.WriteReturn != 0) return _company.WriteReturn;
            if (!_company.DiscardWrites)
            {
                var saved = _row.Copy();
                _company.Stored[_row.Code] = saved;
                _company.AfterWrite?.Invoke(saved);
            }
            if (_company.ThrowAfterWrite) throw new COMException("Connection lost during write", -7002);
            return 0;
        }
    }

    public sealed class FakeLines
    {
        private readonly List<FakeLine> _rows;
        private readonly bool _failUdf;
        private int _index;
        public FakeLines(List<FakeLine> rows, bool failUdf) { _rows = rows; _failUdf = failUdf; }
        public int Count => _rows.Count;
        public void SetCurrentLine(int index)
        {
            if (index < 0 || index >= Count) throw new COMException("Invalid line", -5002);
            _index = index;
        }
        public void Add() { _rows.Add(new FakeLine()); _index = _rows.Count - 1; }
        public string STACode { get => _rows[_index].STACode; set => _rows[_index].STACode = value; }
        public string CST { get => _rows[_index].CST; set => _rows[_index].CST = value; }
        public double Rate { get => _rows[_index].Rate; set => _rows[_index].Rate = value; }
        public FakeUserFields UserFields => new(_rows[_index].User, _failUdf);
    }

    public sealed class FakeUserFields
    {
        public FakeFields Fields { get; }
        public FakeUserFields(Dictionary<string, object?> values, bool fail) => Fields = new(values, fail);
    }
    public sealed class FakeFields
    {
        private readonly Dictionary<string, object?> _values;
        private readonly bool _fail;
        public FakeFields(Dictionary<string, object?> values, bool fail) { _values = values; _fail = fail; }
        public FakeField Item(string name)
        {
            if (_fail) throw new COMException("UDF access denied", -7003);
            if (!_values.ContainsKey(name)) throw new COMException("Unknown user field", -5002);
            return new FakeField(_values, name);
        }
    }
    public sealed class FakeField
    {
        private readonly Dictionary<string, object?> _values;
        private readonly string _name;
        public FakeField(Dictionary<string, object?> values, string name) { _values = values; _name = name; }
        public object? Value { get => _values[_name]; set => _values[_name] = value; }
    }
}
