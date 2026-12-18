using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Racing.SovietCityFreeDrive.Landmarks
{
    // Bakes static exterior prefabs with simple colliders and no runtime behaviours.
    public static class LandmarkBuilder
    {
        public const string Root = "Assets/SovietCityFreeDrive/Landmarks";
        public const string Prefix = Root + "/Prefabs/";
        static readonly string[] Names = {
            "StationMain","StationCanopy","StationDepot","StationLodgeA","StationLodgeB","StationPavilion","StationStore",
            "EnergoTowerA","EnergoTowerB","EnergoHall","EnergoService","EnergoVisitor","EnergoGate"
        };
        // Exact primary collision body X,Y,Z (m), offset along Z where building front has a step.
        static readonly Vector4[] Bodies = {
            new Vector4(21.54f,5.27f,10.02f,.40f), Vector4.zero,
            new Vector4(17.12f,5.18f,7.25f,.235f), new Vector4(12.23f,4.63f,8.69f,.12f),
            new Vector4(12.23f,4.63f,8.69f,.12f), new Vector4(9.07f,3.15f,6.70f,.24f),
            new Vector4(15.34f,4.08f,7.27f,.13f), Vector4.zero, Vector4.zero,
            new Vector4(45.9f,9.12f,17.92f,.31f), new Vector4(20.92f,5.27f,12.12f,.50f),
            new Vector4(17.38f,4.57f,9.05f,.327f), new Vector4(9.26f,3.45f,6.59f,.22f)
        };

        [MenuItem("Tools/Soviet City Free Drive/Build Station and Severny Exteriors")]
        public static void Build()
        {
            Folder(Root + "/Meshes"); Folder(Root + "/Materials"); Folder(Root + "/Prefabs");
            Texture2D albedo = ImportTex("Base", true, false, false, 2048);
            Texture2D norm = ImportTex("Normal", false, true, false, 1024);
            Texture2D metal = ImportTex("MetalSmooth", false, false, true, 1024);
            Texture2D em = ImportTex("Emission", true, false, false, 512);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader) throw new InvalidOperationException("URP Lit shader required by station and Severny.");
            var material = new Material(shader) {name="LS_DistrictExterior",enableInstancing=true};
            material.SetTexture("_BaseMap", albedo);
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BumpMap", norm);
            material.SetFloat("_BumpScale", .65f);
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_MetallicGlossMap", metal);
            material.SetFloat("_Metallic", 1f);
            material.SetFloat("_Smoothness", .87f);
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.SetTexture("_EmissionMap", em);
            material.SetColor("_EmissionColor", new Color(.86f,.86f,.86f,1));
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            var shared = SaveObject(material, Root+"/Materials/LS_DistrictExterior.mat");
            for(int i=0;i<Names.Length;i++) BuildPrefab(i,shared);
            AssetDatabase.SaveAssets();
            Debug.Log("SCFD_LANDMARKS_BUILT prefabs="+Names.Length+" district=Station,Severny layers=2LOD+physics");
        }
        static void Folder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int k=path.LastIndexOf('/');
            Folder(path.Substring(0,k));
            AssetDatabase.CreateFolder(path.Substring(0,k),path.Substring(k+1));
        }
        static Texture2D ImportTex(string name,bool srgb,bool normal,bool alpha,int size)
        {
            var path=Root+"/Textures/LS_"+name+".png";
            var t=AssetImporter.GetAtPath(path) as TextureImporter;
            if(t==null) throw new FileNotFoundException(path);
            TextureImporterType type=normal?TextureImporterType.NormalMap:TextureImporterType.Default;
            TextureImporterAlphaSource al=alpha?TextureImporterAlphaSource.FromInput:TextureImporterAlphaSource.None;
            bool dirty=t.textureType!=type || t.sRGBTexture!=srgb || t.alphaSource!=al ||
                       !t.mipmapEnabled || t.wrapMode!=TextureWrapMode.Clamp ||
                       t.filterMode!=FilterMode.Trilinear || t.maxTextureSize!=size ||
                       t.anisoLevel!=4 || t.convertToNormalmap || t.isReadable;
            if(dirty) {
                t.textureType=type;t.sRGBTexture=srgb;t.alphaSource=al;t.mipmapEnabled=true;
                t.wrapMode=TextureWrapMode.Clamp;t.filterMode=FilterMode.Trilinear;t.anisoLevel=4;
                t.maxTextureSize=size;t.convertToNormalmap=false;t.isReadable=false;t.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
        static T SaveObject<T>(T value,string path) where T:UnityEngine.Object
        {
            var old=AssetDatabase.LoadAssetAtPath<T>(path);
            if(old==null){AssetDatabase.CreateAsset(value,path);return value;}
            EditorUtility.CopySerialized(value,old);
            EditorUtility.SetDirty(old);UnityEngine.Object.DestroyImmediate(value);return old;
        }
        static Mesh LoadMesh(string name)
        {
            var file=AssetDatabase.LoadAssetAtPath<TextAsset>(Root+"/Source/"+name+".bytes");
            if (!file)throw new FileNotFoundException(name);
            using(var reader=new BinaryReader(new MemoryStream(file.bytes)))
            {
                if(reader.ReadUInt32()!=0x314D534C)throw new InvalidDataException(name);
                int n=reader.ReadInt32(),nix=reader.ReadInt32();
                if(n<3||n>250000||nix<3||nix>1000000||nix%3!=0) throw new InvalidDataException(name);
                var pos=new Vector3[n];var normals=new Vector3[n];var uv=new Vector2[n];
                for(int i=0;i<n;i++)
                {
                    pos[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    normals[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    uv[i]=new Vector2(reader.ReadSingle(),reader.ReadSingle());
                }
                var ix=new int[nix];for(int i=0;i<nix;i++) ix[i]=reader.ReadInt32();
                if(reader.BaseStream.Position!=reader.BaseStream.Length)throw new InvalidDataException("trailing mesh data");
                var mesh=new Mesh{name=name,indexFormat=n>65535?IndexFormat.UInt32:IndexFormat.UInt16};
                mesh.vertices=pos;mesh.normals=normals;mesh.uv=uv;mesh.SetTriangles(ix,0);mesh.RecalculateTangents();mesh.RecalculateBounds();
                return SaveObject(mesh,Root+"/Meshes/"+name+".asset");
            }
        }
        static void BuildPrefab(int id,Material material)
        {
            string name=Names[id];
            var go=new GameObject(name);
            try
            {
                var lods=new LOD[2];
                for(int lod=0;lod<lods.Length;lod++)
                {
                    var child=new GameObject("Geometry_LOD"+lod);
                    child.transform.SetParent(go.transform,false);
                    GameObjectUtility.SetStaticEditorFlags(child,StaticEditorFlags.OccludeeStatic|StaticEditorFlags.ReflectionProbeStatic);
                    child.AddComponent<MeshFilter>().sharedMesh=LoadMesh(name+"_LOD"+lod);
                    var mr=child.AddComponent<MeshRenderer>();mr.sharedMaterial=material;
                    mr.shadowCastingMode=ShadowCastingMode.On;mr.receiveShadows=true;
                    mr.lightProbeUsage=LightProbeUsage.BlendProbes;
                    lods[lod]=new LOD(lod==0?.114f:.003f,new Renderer[]{mr});
                }
                var group=go.AddComponent<LODGroup>();group.fadeMode=LODFadeMode.None;group.SetLODs(lods);group.RecalculateBounds();
                var body=Bodies[id];
                if(body.x>0)Box(go,"MainBody",new Vector3(0,body.y*.5f,body.w),new Vector3(body.x,body.y,body.z));
                switch(name)
                {
                    case "StationMain":
                        Box(go,"Vestibule",new Vector3(0,2.733f,-4.82f),new Vector3(5.75f,5.46f,1.87f));
                        Box(go,"EntrySteps",new Vector3(0,.15f,-5.62f),new Vector3(5.35f,.30f,1.78f));
                        Marker(go,"SCFD_Station_EnvLight",new Vector3(-1.35f,3.08f,-5.94f));
                        break;
                    case "StationCanopy":
                        Box(go,"RaisedPlatform",new Vector3(0,.17f,0),new Vector3(22.84f,.34f,6.88f));
                        for(int j=0;j<5;j++)Box(go,"Column"+j,new Vector3((j-2)*4.43f,2.16f,.54f),new Vector3(.21f,3.65f,.21f));
                        Marker(go,"SCFD_Canopy_EnvLight",new Vector3(0,3.81f,-.39f));
                        break;
                    case "EnergoTowerA":
                    case "EnergoTowerB":
                        TowerBody(go,name,name=="EnergoTowerA"?11.12f:12.10f,name=="EnergoTowerA"?35.6f:40.5f);
                        break;
                    case "EnergoHall":
                        Box(go,"UpperVolume",new Vector3(0,11.0f,1.9f),new Vector3(43.89f,4.0f,12.76f));
                        break;
                    case "EnergoVisitor":
                        Box(go,"EntryTower",new Vector3(6.10f,3.15f,-3.90f),new Vector3(4.42f,5.88f,1.91f));
                        Marker(go,"SCFD_Visitor_EnvLight",new Vector3(.50f,3.42f,-4.74f));
                        break;
                    case "EnergoGate":
                        Marker(go,"SCFD_Severny_EnvLight",new Vector3(3.21f,2.575f,-3.52f));
                        break;
                }
                string path=Prefix+name+".prefab";bool ok;
                var saved=PrefabUtility.SaveAsPrefabAsset(go,path,out ok);
                if(!ok||!saved)throw new IOException("Unable to save "+path);
            }
            finally{UnityEngine.Object.DestroyImmediate(go);}
        }
        static void Box(GameObject go,string name,Vector3 c,Vector3 s)
        {
            var col=new GameObject("Collision_"+name);col.transform.SetParent(go.transform,false);
            var bx=col.AddComponent<BoxCollider>();bx.center=c;bx.size=s;
        }
        static void Marker(GameObject go,string name,Vector3 p)
        {
            var o=new GameObject(name);o.transform.SetParent(go.transform,false);
            o.transform.localPosition=p;
            o.transform.localRotation=Quaternion.LookRotation(new Vector3(0,-1,-.28f),Vector3.forward);
        }
        static void TowerBody(GameObject go,string name,float radius,float height)
        {
            // 16-face sculptural exterior blockout; no real facility interior or simulation.
            const int N=16;
            var p=new Vector3[2*N+2];var idx=new int[N*12];
            var m=new Mesh{name=name+"_PublicCollision"};
            p[2*N]=Vector3.zero; p[2*N+1]=new Vector3(0,height*.31f,0);
            for (int i=0;i<N;i++) {
                float a=i*Mathf.PI*2/N; var v=new Vector3(Mathf.Sin(a),0,Mathf.Cos(a));
                p[i]=v*radius*.976f;
                p[i+N]=v*radius*.68f+new Vector3(0,height*.31f,0);
                int j=(i+1)%N;int k=i*12;
                idx[k]=i;idx[k+1]=j;idx[k+2]=j+N;idx[k+3]=i;idx[k+4]=j+N;idx[k+5]=i+N;
                idx[k+6]=2*N;idx[k+7]=j;idx[k+8]=i;
                idx[k+9]=2*N+1;idx[k+10]=i+N;idx[k+11]=j+N;
            }
            m.vertices=p;m.SetTriangles(idx,0);m.RecalculateBounds();m.RecalculateNormals();
            var o=new GameObject("Collision_PublicExterior");o.transform.SetParent(go.transform,false);
            var mc=o.AddComponent<MeshCollider>();
            mc.convex=true;mc.sharedMesh=SaveObject(m,Root+"/Meshes/"+name+"_PublicCollision.asset");
        }
    }
}