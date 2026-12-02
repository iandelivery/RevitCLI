using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ViewEligibilityGen
{
    public sealed class MatrixCell
    {
        public string Op = "";
        public string ViewType = "";
        public string ViewName = "";
        public bool IsTemplate;
        public bool? IsPerspective;
        public bool? IsLocked;
        public string Outcome = "";
        public string? ExceptionType;
        public string? Message;
        public long? ArtifactBytes;
        public bool? ViewWasActive;
        public bool? PredicateCanAdd;
        public bool? PredicateCanDuplicate;
        public string Notes = "";
    }

    public sealed class Matrix
    {
        public string Version = "";
        public string Build = "";
        public string[] ViewTypes = Array.Empty<string>();
        public List<MatrixCell> Cells = new List<MatrixCell>();

        public static Matrix Load(string path)
        {
            var root = JObject.Parse(File.ReadAllText(path));
            var matrix = new Matrix
            {
                Version = (string?)root["revit_version"] ?? "",
                Build = (string?)root["revit_build"] ?? "",
                ViewTypes = root["view_types"]?.Select(t => (string)t!).ToArray() ?? Array.Empty<string>()
            };
            foreach (var c in (JArray)root["cells"]!)
            {
                var cell = new MatrixCell
                {
                    Op = (string?)c["op"] ?? "",
                    ViewType = (string?)c["view_type"] ?? "",
                    ViewName = (string?)c["view_name"] ?? "",
                    IsTemplate = (bool?)c["is_template"] ?? false,
                    Outcome = (string?)c["outcome"] ?? "",
                    ExceptionType = (string?)c["exception_type"],
                    Message = (string?)c["message"],
                    ArtifactBytes = (long?)c["artifact_bytes"],
                    ViewWasActive = (bool?)c["view_was_active"],
                    Notes = (string?)c["notes"] ?? ""
                };
                var persp = c["is_perspective"];
                cell.IsPerspective = persp == null || persp.Type != JTokenType.Boolean ? null : (bool?)persp;
                cell.IsLocked = ReadBool(c["is_locked"]);
                cell.PredicateCanAdd = ReadBool(c["predicate_can_add"]);
                cell.PredicateCanDuplicate = ReadBool(c["predicate_can_duplicate"]);
                matrix.Cells.Add(cell);
            }
            return matrix;
        }

        private static bool? ReadBool(JToken? token)
        {
            return token == null || token.Type != JTokenType.Boolean ? null : (bool?)token;
        }
    }

    public sealed class PolicyDefinition
    {
        public string Name = "";
        public string[] Ops = Array.Empty<string>();
        public string[] Commands = Array.Empty<string>();
    }

    public sealed class StrictnessRelation
    {
        public string Stricter = "";
        public string Weaker = "";
    }

    public sealed class ProductRejection
    {
        public string Policy = "";
        public string[] ViewTypes = Array.Empty<string>();
        public bool? IsPerspective;
        public bool? IsLocked;
        public string Reason = "";
    }

    public sealed class PolicySet
    {
        public string HitPolicy = "";
        public List<PolicyDefinition> Policies = new List<PolicyDefinition>();
        public List<StrictnessRelation> Strictness = new List<StrictnessRelation>();
        public List<ProductRejection> ProductRejections = new List<ProductRejection>();

        public static PolicySet Load(string path)
        {
            var root = JObject.Parse(File.ReadAllText(path));
            var set = new PolicySet { HitPolicy = (string?)root["hit_policy"] ?? "" };
            foreach (var p in (JArray)root["policies"]!)
            {
                set.Policies.Add(new PolicyDefinition
                {
                    Name = (string)p["name"]!,
                    Ops = p["ops"]!.Select(o => (string)o!).ToArray(),
                    Commands = p["commands"]!.Select(o => (string)o!).ToArray()
                });
            }
            foreach (var r in (JArray?)root["strictness"] ?? new JArray())
            {
                set.Strictness.Add(new StrictnessRelation { Stricter = (string)r["stricter"]!, Weaker = (string)r["weaker"]! });
            }
            foreach (var r in (JArray?)root["product_rejections"] ?? new JArray())
            {
                set.ProductRejections.Add(new ProductRejection
                {
                    Policy = (string)r["policy"]!,
                    ViewTypes = r["view_types"]!.Select(o => (string)o!).ToArray(),
                    IsPerspective = (bool?)r["is_perspective"],
                    IsLocked = (bool?)r["is_locked"],
                    Reason = (string?)r["reason"] ?? ""
                });
            }
            return set;
        }
    }
}
