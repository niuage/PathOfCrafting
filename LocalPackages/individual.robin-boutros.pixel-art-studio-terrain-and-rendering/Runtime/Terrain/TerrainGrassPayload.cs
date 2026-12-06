using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
namespace TerrainAuthoring
{
    public sealed class TerrainGrassPayload : ScriptableObject
    {
        // Native float precision in a compact little-endian instance buffer.
        [SerializeField,HideInInspector] byte[] data=Array.Empty<byte>();
        // Optional additive channel: old 46-byte payloads remain readable without conversion.
        [SerializeField,HideInInspector] byte[] surfaceNormals=Array.Empty<byte>();
        const int InstanceBytes=46;
        public void WriteInstances(IReadOnlyList<TerrainGrassInstance> instances)
        {
            using(var stream=new MemoryStream(4+instances.Count*InstanceBytes))using(var writer=new BinaryWriter(stream))
            {
                writer.Write(instances.Count);
                foreach(var item in instances)
                {
                    writer.Write(item.position.x);writer.Write(item.position.y);writer.Write(item.position.z);
                    writer.Write(item.normal.x);writer.Write(item.normal.y);writer.Write(item.normal.z);
                    writer.Write(item.color.r);writer.Write(item.color.g);writer.Write(item.color.b);writer.Write(item.color.a);
                    writer.Write((byte)item.style);writer.Write(item.index);writer.Write(item.forced);
                }
                data=stream.ToArray();
            }
            using(var stream=new MemoryStream(instances.Count*12))using(var writer=new BinaryWriter(stream))
            {
                foreach(var item in instances){var n=item.shadingNormal.sqrMagnitude>.5f?item.shadingNormal:item.normal;writer.Write(n.x);writer.Write(n.y);writer.Write(n.z);}
                surfaceNormals=stream.ToArray();
            }
        }
        public List<TerrainGrassInstance> ReadInstances()
        {
            if(data.Length==0)return new List<TerrainGrassInstance>();
            using(var reader=new BinaryReader(new MemoryStream(data,false)))
            {
                int count=reader.ReadInt32();if(count<0||data.LongLength!=4L+(long)count*InstanceBytes)throw new InvalidDataException("Invalid saved terrain grass buffer: "+name);
                var result=new List<TerrainGrassInstance>(count);
                for(int i=0;i<count;i++)result.Add(new TerrainGrassInstance{position=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),normal=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),color=new Color(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle()),style=reader.ReadByte(),index=reader.ReadInt32(),forced=reader.ReadBoolean()});
                if(surfaceNormals!=null&&surfaceNormals.Length>0)
                {
                    if(surfaceNormals.LongLength!=(long)count*12)throw new InvalidDataException("Invalid saved terrain grass surface normals: "+name);
                    using(var normals=new BinaryReader(new MemoryStream(surfaceNormals,false)))
                        for(int i=0;i<count;i++){var g=result[i];g.shadingNormal=new Vector3(normals.ReadSingle(),normals.ReadSingle(),normals.ReadSingle());result[i]=g;}
                }
                return result;
            }
        }
    }
}
