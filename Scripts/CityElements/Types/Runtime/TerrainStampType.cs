using RC = RuntimeCalculator;

namespace CityElements.Types.Runtime {
    //the terrain stamp of a type (see Types.TerrainStampInfo), its expressions compiled for the variables of the type
    public class TerrainStampType {
        //the values of an element, evaluated when it's rebuilt
        public class Values {
            public bool enabled;
            public float depth, margin, paintMargin, falloff, maxRaise, maxLower;
            public bool linearFalloff;
            public int priority;
            public bool hole;
            public string paintLayer;
            public bool paintFalloff;
            public string level; //see TerrainStampInfo.level, null for "outline"

            public bool SameAs(Values other) {
                return other != null && enabled == other.enabled && depth == other.depth && margin == other.margin && paintMargin == other.paintMargin && falloff == other.falloff
                    && maxRaise == other.maxRaise && maxLower == other.maxLower && linearFalloff == other.linearFalloff && priority == other.priority
                    && hole == other.hole && paintLayer == other.paintLayer && paintFalloff == other.paintFalloff && level == other.level;
            }
        }

        readonly RC.Booleans.Boolean enabled, hole, paintFalloff;
        readonly RC.Numbers.Number depth, margin, paintMargin, falloff, maxRaise, maxLower, priority;
        readonly bool linearFalloff;
        readonly string paintLayer, level;

        //null if the type doesn't stamp the terrain
        public static TerrainStampType Create(TerrainStampInfo info, RC.VariableContainer variableContainer) {
            if (info == null) return null;
            return new TerrainStampType(info, variableContainer);
        }

        TerrainStampType(TerrainStampInfo info, RC.VariableContainer vc) {
            enabled = Boolean(info.enabled, true, vc);
            hole = Boolean(info.hole, false, vc);
            paintFalloff = Boolean(info.paintFalloff, false, vc);
            depth = Number(info.depth, 0, vc);
            margin = Number(info.margin, 0, vc);
            paintMargin = info.paintMargin == null ? null : Number(info.paintMargin, 0, vc); //null: the margin
            falloff = Number(info.falloff, 0, vc);
            maxRaise = Number(info.maxRaise, float.PositiveInfinity, vc);
            maxLower = Number(info.maxLower, float.PositiveInfinity, vc);
            priority = Number(info.priority, 0, vc);
            linearFalloff = info.falloffCurve == "linear";
            paintLayer = string.IsNullOrEmpty(info.paintLayer) ? null : info.paintLayer;
            level = info.level == null || info.level == "outline" ? null : info.level;
            if (level != null && level != "lowest" && level != "highest" && level != "mean") {
                GameEngine.LogWarning("Unknown terrain stamp level '" + info.level + "' (outline, lowest, highest or mean): outline is used.");
                level = null;
            }
        }

        //a plain value or an expression; null for the default
        static string ToExpression(object value) {
            switch (value) {
                case null: return null;
                case bool b: return b ? "true" : "false";
                case string s: return s;
                default: return System.Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        static RC.Booleans.Boolean Boolean(object value, bool defaultValue, RC.VariableContainer vc) {
            var expression = ToExpression(value) ?? (defaultValue ? "true" : "false");
            var res = RC.Parsers.BooleanParser.ParseExpression(expression);
            res.SetIndices(vc);
            return res;
        }

        //the infinite default isn't an expression: null
        static RC.Numbers.Number Number(object value, float defaultValue, RC.VariableContainer vc) {
            var expression = ToExpression(value);
            if (expression == null) {
                if (float.IsInfinity(defaultValue)) return null;
                expression = System.Convert.ToString(defaultValue, System.Globalization.CultureInfo.InvariantCulture);
            }
            var res = RC.Parsers.FloatParser.ParseExpression(expression);
            res.SetIndices(vc);
            return res;
        }

        static float Value(RC.Numbers.Number number, RC.VariableContainer vars) {
            if (number == null) return float.PositiveInfinity;
            var res = number.GetValue(vars);
            return float.IsNaN(res) ? 0 : res;
        }

        //vars: the variables of the element, filled
        public Values Evaluate(RC.VariableContainer vars) {
            var marginValue = System.Math.Max(0, Value(margin, vars));
            return new Values {
                enabled = enabled.GetValue(vars),
                depth = Value(depth, vars),
                margin = marginValue,
                paintMargin = paintMargin == null ? marginValue : System.Math.Max(0, Value(paintMargin, vars)),
                falloff = System.Math.Max(0, Value(falloff, vars)),
                maxRaise = System.Math.Max(0, Value(maxRaise, vars)),
                maxLower = System.Math.Max(0, Value(maxLower, vars)),
                linearFalloff = linearFalloff,
                priority = (int)System.Math.Round(Value(priority, vars)),
                hole = hole.GetValue(vars),
                paintLayer = paintLayer,
                paintFalloff = paintFalloff.GetValue(vars),
                level = level
            };
        }
    }
}
