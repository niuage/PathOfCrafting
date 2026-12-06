using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TerrainAuthoring.Editor
{
    /// <summary>
    /// Canonical persisted source signature, schema v2. Existing v1 completions require one regeneration.
    /// Bulk terrain arrays use native JSON serialization; every call still reads their actual contents.
    /// No scene identity, instance ID, working mesh or source notification revision enters the signature.
    /// </summary>
    internal static class TerrainScatterFingerprint
    {
        static readonly HashSet<string> TerrainSkip=new HashSet<string>{"identity","bakedData","chunks"};
        internal static string Compute(TerrainScatterOwner owner,TerrainScatterObstacles obstacles)
        {
            if(!owner||!owner.Terrain)throw new ArgumentException("Scatter needs a terrain owner.",nameof(owner));
            if(obstacles==null)throw new ArgumentNullException(nameof(obstacles));
            var call=new Context();var output=new StringBuilder("scatter-v2|");
            Token(output,TerrainScatterAuthoring.MatrixKey(owner.transform.localToWorldMatrix));
            call.Serialize(output,owner.Terrain,TerrainSkip);
            var chunks=owner.Terrain.chunks;
            output.Append("|chunks|").Append(chunks==null?-1:chunks.Count);
            if(chunks!=null)
            {
                // Coordinate order is stable across save, reconstruction and whole-owner duplication.
                foreach(var chunk in chunks.OrderBy(c=>c==null?int.MinValue:c.coordinate.x).ThenBy(c=>c==null?int.MinValue:c.coordinate.y))
                {
                    output.Append('|');Token(output,chunk==null?"null":Hash128.Compute(JsonUtility.ToJson(chunk)).ToString());
                }
            }
            output.Append("|owner|").Append(owner.ObstacleLayers.value).Append('|').Append(owner.CandidateBudget).Append('|').Append(owner.InstanceBudget).Append('|').Append(owner.ComparisonBudget);
            Token(output,call.Mask(owner.ExclusionMask));
            foreach(var region in owner.Regions.Where(r=>r).OrderBy(r=>r.LayoutId,StringComparer.Ordinal))
            {
                output.Append("|region|");Token(output,region.LayoutId);
                output.Append('|').Append(region.enabled?'1':'0').Append('|').Append(region.gameObject.activeInHierarchy?'1':'0').Append('|').Append((int)region.Mode).Append('|').Append(region.Seed);
                Token(output,F(region.DensityMultiplier));Token(output,F(region.Width));Token(output,F(region.EdgeFalloff));Token(output,call.Mask(region.Mask));
                Token(output,TerrainScatterAuthoring.MatrixKey(owner.transform.worldToLocalMatrix*region.transform.localToWorldMatrix));
                if(region.Container)call.Serialize(output,region.Container,null);
                if(region.Profile)
                {
                    Token(output,call.Asset(region.Profile));Token(output,call.Profile(region.Profile));
                }
                else Token(output,"missing-profile");
            }
            foreach(string descriptor in obstacles.Descriptors){output.Append("|obstacle|");Token(output,descriptor);}
            return Hash128.Compute(output.ToString()).ToString();
        }
        /// <summary>Canonical global solver dependencies. Local chunks, masks and regions are compared separately.</summary>
        internal static string GlobalSettings(TerrainScatterOwner owner)
        {
            if(!owner||!owner.Terrain)throw new ArgumentException("Scatter needs a terrain owner.",nameof(owner));
            var call=new Context();var output=new StringBuilder("scatter-global-v2|");
            Token(output,TerrainScatterAuthoring.MatrixKey(owner.transform.localToWorldMatrix));
            call.Serialize(output,owner.Terrain,TerrainSkip);
            output.Append("|owner|").Append(owner.ObstacleLayers.value).Append('|').Append(owner.CandidateBudget).Append('|').Append(owner.InstanceBudget).Append('|').Append(owner.ComparisonBudget);
            return Hash128.Compute(output.ToString()).ToString();
        }
        /// <summary>Current serialized profile values and canonical asset dependencies, including unsaved profile edits.</summary>
        internal static string Profile(TerrainScatterProfile profile)
        {
            if(!profile)return Hash128.Compute("missing-profile").ToString();
            var call=new Context();var output=new StringBuilder("scatter-profile-v2|");
            Token(output,call.Asset(profile));Token(output,call.Profile(profile));
            return Hash128.Compute(output.ToString()).ToString();
        }
        static string F(float number)=>number.ToString("R",CultureInfo.InvariantCulture);
        static void Token(StringBuilder output,string text)
        {output.Append('|').Append(text==null?-1:text.Length).Append(':');if(text!=null)output.Append(text);}
        sealed class Context
        {
            readonly Dictionary<Object,string> assets=new Dictionary<Object,string>();
            readonly Dictionary<string,string> dependencies=new Dictionary<string,string>(StringComparer.Ordinal);
            readonly Dictionary<TerrainScatterProfile,string> profiles=new Dictionary<TerrainScatterProfile,string>();
            readonly Dictionary<TerrainScatterMask,string> masks=new Dictionary<TerrainScatterMask,string>();
            internal string Mask(TerrainScatterMask mask)
            {
                if(mask==null)return "null";
                if(!masks.TryGetValue(mask,out var text))masks.Add(mask,text=JsonUtility.ToJson(mask));return text;
            }
            internal string Profile(TerrainScatterProfile profile)
            {
                if(!profiles.TryGetValue(profile,out var text))
                {var builder=new StringBuilder();Serialize(builder,profile,null);profiles.Add(profile,text=builder.ToString());}
                return text;
            }
            internal string Asset(Object value)
            {
                if(!value)return "null";
                if(assets.TryGetValue(value,out var key))return key;
                if(EditorUtility.IsPersistent(value)&&AssetDatabase.TryGetGUIDAndLocalFileIdentifier(value,out string guid,out long local))
                {
                    string path=AssetDatabase.GetAssetPath(value);
                    if(!dependencies.TryGetValue(path,out var dependency))dependencies.Add(path,dependency=AssetDatabase.GetAssetDependencyHash(path).ToString());
                    key=guid+":"+local.ToString(CultureInfo.InvariantCulture)+":"+dependency;
                }
                else if(value is Component component)key=value.GetType().FullName+":"+TerrainScatterAuthoring.HierarchyKey(component.transform);
                else if(value is GameObject go)key="object:"+TerrainScatterAuthoring.HierarchyKey(go.transform);
                else key=value.GetType().FullName+":"+value.name;
                assets.Add(value,key);return key;
            }
            internal void Serialize(StringBuilder output,Object target,HashSet<string> skip)
            {
                using(var serialized=new SerializedObject(target))
                {
                    var property=serialized.GetIterator();bool enter=true;
                    while(property.Next(enter))
                    {
                        enter=true;
                        if(property.depth==0&&(BuiltIn(property.name)||(skip!=null&&skip.Contains(property.name)))){enter=false;continue;}
                        Token(output,property.propertyPath);output.Append('=').Append((int)property.propertyType).Append(':');
                        switch(property.propertyType)
                        {
                            case SerializedPropertyType.ObjectReference:Token(output,Asset(property.objectReferenceValue));break;
                            case SerializedPropertyType.Integer:output.Append(property.longValue);break;
                            case SerializedPropertyType.Boolean:output.Append(property.boolValue?'1':'0');break;
                            case SerializedPropertyType.Float:output.Append(property.doubleValue.ToString("R",CultureInfo.InvariantCulture));break;
                            case SerializedPropertyType.String:Token(output,property.stringValue);break;
                            case SerializedPropertyType.Enum:output.Append(property.intValue);break;
                            case SerializedPropertyType.Vector2:var v2=property.vector2Value;output.Append(F(v2.x)).Append(',').Append(F(v2.y));break;
                            case SerializedPropertyType.Vector3:Vector(output,property.vector3Value);break;
                            case SerializedPropertyType.Vector4:var v4=property.vector4Value;output.Append(F(v4.x)).Append(',').Append(F(v4.y)).Append(',').Append(F(v4.z)).Append(',').Append(F(v4.w));break;
                            case SerializedPropertyType.Quaternion:var q=property.quaternionValue;output.Append(F(q.x)).Append(',').Append(F(q.y)).Append(',').Append(F(q.z)).Append(',').Append(F(q.w));break;
                            case SerializedPropertyType.Color:var color=property.colorValue;output.Append(F(color.r)).Append(',').Append(F(color.g)).Append(',').Append(F(color.b)).Append(',').Append(F(color.a));break;
                            case SerializedPropertyType.Bounds:Token(output,TerrainScatterAuthoring.BoundsKey(property.boundsValue));break;
                            case SerializedPropertyType.Rect:var rect=property.rectValue;output.Append(F(rect.x)).Append(',').Append(F(rect.y)).Append(',').Append(F(rect.width)).Append(',').Append(F(rect.height));break;
                            case SerializedPropertyType.Vector2Int:var i2=property.vector2IntValue;output.Append(i2.x).Append(',').Append(i2.y);break;
                            case SerializedPropertyType.Vector3Int:var i3=property.vector3IntValue;output.Append(i3.x).Append(',').Append(i3.y).Append(',').Append(i3.z);break;
                            case SerializedPropertyType.ArraySize:output.Append(property.intValue);break;
                            case SerializedPropertyType.Hash128:output.Append(property.hash128Value);break;
                        }
                    }
                }
            }
            static void Vector(StringBuilder output,Vector3 vector)=>output.Append(F(vector.x)).Append(',').Append(F(vector.y)).Append(',').Append(F(vector.z));
            static bool BuiltIn(string name)=>name=="m_ObjectHideFlags"||name=="m_CorrespondingSourceObject"||name=="m_PrefabInstance"||name=="m_PrefabAsset"||name=="m_GameObject"||name=="m_Enabled"||name=="m_EditorHideFlags"||name=="m_Script"||name=="m_Name"||name=="m_EditorClassIdentifier";
        }
    }
}
