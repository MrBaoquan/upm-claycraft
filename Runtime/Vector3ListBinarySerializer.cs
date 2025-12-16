using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class Vector3ListBinarySerializer
{
    public static void Save(string path, List<Vector3> list)
    {
        using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (BinaryWriter writer = new BinaryWriter(fs))
        {
            // 写入列表长度
            writer.Write(list.Count);

            // 写入每个 Vector3 的 x, y, z
            foreach (var v in list)
            {
                writer.Write(v.x);
                writer.Write(v.y);
                writer.Write(v.z);
            }
        }
    }

    public static List<Vector3> Load(string path)
    {
        var list = new List<Vector3>();

        if (!File.Exists(path))
        {
            Debug.LogError("File not found: " + path);
            return list;
        }

        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
        using (BinaryReader reader = new BinaryReader(fs))
        {
            // 读取列表长度
            int count = reader.ReadInt32();

            for (int i = 0; i < count; i++)
            {
                float x = reader.ReadSingle();
                float y = reader.ReadSingle();
                float z = reader.ReadSingle();
                list.Add(new Vector3(x, y, z));
            }
        }

        return list;
    }
}
