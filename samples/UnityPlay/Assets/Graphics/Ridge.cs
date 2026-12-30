using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using V = UnityEngine.Vector3;
using T = UnityEngine.Transform;

public partial class Demo
{
    const int gunmetal = 0x283846, steel = 0x657584, ice = 0xd7edf2, slate = 0x425369, amber = 0xffac32;
    readonly List<(Mesh mesh, Material material)> ridge = new();
    Material ridgeGround;

    // Non-moving parts share a draw per material, including after a restart.
    void buildRidge()
    {
        var root = group(scene);
        commandPost(root);
        for (int s = -1; s <= 1; s += 2) treeline(root, s);
        for (int i = 0; i < 7; i++)
        {
            float a = i * PI2 / 7;
            var scrap = box(root, v(1.1f + Cos(a) * 1.2f, .048f, Sin(a) * .51f), v(.26f, .116f, .14f), i % 2 == 1 ? steel : slate, 0);
            rot(scrap, i * 12, i * 58);
        }
        for (int s = -1; s <= 1; s += 2)
        {
            var wall = group(root, v(s * 9.9f, 0, s < 0 ? 2.8f : .12f), -16);
            for (int i = 0; i < 3; i++)
            {
                var bar = group(wall, v(0, 0, (i - 1) * .74f));
                box(bar, up * .19f, v(.26f, .38f, .68f), steel, .025f);
                box(bar, up * .41f, v(.24f, .08f, .69f), ice, .025f);
                for (int j = -1; j <= 1; j++)
                    rot(box(bar, v(-s * .137f, .21f, j * .21f), v(.026f, .31f, .10f), amber, 0), 16);
            }
        }
        var batches = new Dictionary<Material, List<CombineInstance>>();
        var toScene = scene.worldToLocalMatrix;
        foreach (var part in root.GetComponentsInChildren<MeshFilter>())
        {
            var material = part.GetComponent<MeshRenderer>().sharedMaterial;
            if (!batches.TryGetValue(material, out var list)) batches[material] = list = new();
            list.Add(new CombineInstance { mesh = part.sharedMesh, transform = toScene * part.transform.localToWorldMatrix });
        }
        root.gameObject.SetActive(false);
        Destroy(root.gameObject);
        foreach (var batch in batches)
        {
            var combined = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
            combined.CombineMeshes(batch.Value.ToArray());
            combined.UploadMeshData(true);
            ridge.Add((combined, batch.Key));
        }
    }


    void treeline(T g, int side)
    {
        // Broken ice shelves, exposed rock and snow-covered conifers.
        for (int i = -9; i <= 9; i++)
        {
            float x = i * 1.43f, z = side * rng(6.47f, 7.47f);
            float h = rng(1.15f, 3.14f);
            if (side < 0) h *= .69f;
            int shade = choose(0x425569, 0x58697d, 0x71818a, 0x515d73);
            var peak = group(g, v(x, 0, z), rng(0, 90));
            V rock = v(rng(1.3f, 2.58f), h, rng(1.49f, 2.53f));
            var crag = ball(peak, up * h * .22f, rock, shade, 8, true);
            rot(crag, rng(-17, 17), i * 71, rng(-16, 16));
            var frost = ball(peak, up * h * .399f, rock * .826f, ice, 8, true);
            frost.localRotation = crag.localRotation;
            for (int j = 0; j < 6; j++)
            {
                float r = rng(.10f, .50f);
                ball(g, v(x + rng(-.92f, .92f), .018f, side * rng(4.98f, 6.08f)), v(r, r * .93f, r * .8f), j % 2 == 0 ? shade : ice, 6, true);
            }
            for (int j = 0; j < 2; j++)
            {
                float f = side * rng(5.45f, 6.54f);
                float size = rng(.61f, 1.28f);
                if (side < 0) size = Min(size, .64f + (Abs(f) - 5.45f) * .3f);
                pine(g, v(x + rng(-.94f, .71f), 0, f), size);
            }
        }
        for (int i = 0; i < 9; i++)
        {
            float x = (i - 4) * 2.42f;
            if (i == 1 || i == 7) continue;
            var stake = group(g, v(x, 0, side * 5.09f), rng(-8, 8));
            box(stake, up * .25f, v(.09f, .62f, .125f), gunmetal, 0);
            box(stake, up * .49f, v(.12f, .12f, .14f), lit(0xffc858), 0);
        }
        var ruin = group(g, v(7.1f, 0, side * 5.9f), -11);
        for (int i = 0; i < 3; i++)
        {
            V basePos = v((i - 1) * .94f, .32f);
            box(ruin, basePos, v(.88f, .56f, .56f), 0x59616a, 0);
            box(ruin, basePos + up * .3f, v(.89f, .09f, .58f), ice, .03f);
        }
        for (int j = 0; j < 3; j++)
        {
            var tankTrap = group(g, v(-3.65f + j * .63f, 0, side * 5.04f), 16 + j * 3);
            for (int s = -1; s <= 1; s += 2)
                rot(box(tankTrap, up * .25f, v(.095f, .76f, .15f), gunmetal, 0), 0, 0, s * 44);
            box(tankTrap, up * .25f, v(.135f, .13f, .69f), slate, 0);
        }
    }

    void pine(T groupRoot, V at, float size)
    {
        var tree = group(groupRoot, at, rng(0, 92), size);
        cyl(tree, up * .37f, .079f, .81f, 0x423b39, .7f, 6);
        int needles = choose(0x18383e, 0x215769, 0x125359, 0x21544c);
        for (int i = 0; i < 3; i++)
        {
            float h = .72f + i * .48f, r = .66f - i * .107f;
            cyl(tree, up * h, r, 1.18f, needles, .025f, 7, true);
            cyl(tree, up * (h + .187f), r * .805f, .977f, i == 2 ? ice : 0xa7c6d4, .02f, 7, true);
        }
    }
    void commandPost(T land)
    {
        var g = group(land, v(-9.38f), -12);
        const int side = 0x255b9a, blue = 0x137cd8, armor = 0x637e90, white = 0xb5d0df;
        cyl(g, up * .15f, 1.89f, .31f, gunmetal, .96f, 8, true);
        cyl(g, up * .43f, 1.78f, .47f, armor, .91f, 8, true);
        cyl(g, up * .74f, 1.57f, .17f, side, .99f, 8, true);
        box(g, up * 1.14f, v(2.23f, .78f, 2.08f), gunmetal, .09f);
        box(g, up * 1.52f, v(2.37f, .17f, 2.19f), white);
        box(g, up * 1.65f, v(2.09f, .12f, 1.90f), blue);
        for (int s = -1; s <= 1; s += 2)
        {
            for (int i = -2; i <= 2; i++)
            {
                box(g, v(i * .389f, 1.289f, s * 1.046f), v(.30f, .14f, .045f), lit(0x7beafa), 0);
                box(g, v(1.129f, 1.295f, i * .368f), v(.042f, .153f, .282f), lit(0xffdb87), 0);
            }
            box(g, v(1.13f, .625f, s * 1.032f), v(.536f, 1.02f, .57f), steel);
            box(g, v(1.15f, 1.175f, s * 1.034f), v(.56f, .22f, .612f), blue);
            box(g, v(1.15f, 1.31f, s * 1.034f), v(.32f, .09f, .21f), lit(0x5bf5ff), 0);
        }
        box(g, v(.044f, 1.746f, -.40f), v(1.98f, .03f, .115f), ice, 0);
        box(g, v(.044f, 1.747f, -.19f), v(1.98f, .03f, .071f), ice, 0);
        box(g, v(1.36f, .46f, 0), v(.64f, .9f, 1.25f), slate, .08f);
        for (int i = 0; i < 5; i++) box(g, v(1.69f, .14f + i * .14f, 0), v(.03f, .08f, .92f), gunmetal, 0);
        cyl(g, v(.57f, 1.98f, .54f), .34f, .58f, gunmetal, .78f, 8, true);
        var pole = group(g, v(-.85f, 1.72f, -.74f));
        cyl(pole, up * .94f, .038f, 1.89f, steel, .67f, 8);
        orb(pole, up * 1.9f, .127f, lit(0xff7a31));
        for (int i = 0; i < 6; i++)
        {
            var f = group(pole, v(.103f + i * .186f, 1.47f + .04f * Sin(i), .125f * Sin(i * 1.28f)));
            box(f, V.zero, v(.21f, .57f, .095f), blue, 0);
            box(f, v(0, .001f, -.059f), v(.19f, i == 2 ? .40f : .095f, .022f), ice, 0);
        }
        for (int i = 0; i < 4; i++)
        {
            var supply = group(land, v(-10.5f + i * .75f, .31f, -2.51f), i * 11);
            box(supply, V.zero, v(.61f, .59f, .64f), slate);
            box(supply, up * .292f, v(.64f, .055f, .65f), white);
            for (int j = -1; j <= 1; j += 2) box(supply, right * j * .194f, v(.086f, .66f, .68f), gunmetal, 0);
        }
    }

    T radarDish()
    {
        var dish = group(scene, v(-8.93f, 2.33f, .66f));
        for (int i = -3; i <= 3; i++)
        {
            var rib = rot(group(dish, v(i * .174f, .019f * i * i)), 0, 0, i * 12);
            box(rib, V.zero, v(.208f, .087f, .62f - Abs(i) * .062f), ice, .017f);
        }
        rod(dish, V.zero, up * .52f, .052f, slate);
        orb(dish, up * .52f, .14f, lit(0xffb23a));
        return dish;
    }

    void strategy()
    {
        state.battle = new BattleReport();
        battle = new Battle();
        focus(v(), 22.8f, 44, 3);
        lighting(44, 32, 0x34394f, 0x5a687e, 0xc4a77d, 0x9bb7d6, .33f, v(0, 0, .24f), -.91f);
        var floor = box(scene, v(0, -.09f), v(33, .18f, 27), slate, 0);
        if (!ridgeGround) ridgeGround = new Material(Resources.Load<Shader>("Tundra"));
        floor.GetComponent<MeshRenderer>().sharedMaterial = ridgeGround;
        floor.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (ridge.Count == 0) buildRidge();
        foreach (var batch in ridge)
        {
            var part = group(scene).gameObject;
            part.AddComponent<MeshFilter>().sharedMesh = batch.mesh;
            part.AddComponent<MeshRenderer>().sharedMaterial = batch.material;
        }
        var radar = radarDish();
        var vehicles = new System.Action[battle.tanks.Length];
        for (int i = 0; i < vehicles.Length; i++) vehicles[i] = armoredVehicle(battle.tanks[i]);
        var aircraft = gunship(battle.pilot);
        var board = commandDisplay();
        var effects = art(-8);
        updateScene = () =>
        {
            rot(radar, 0, battle.t * 70, 27);
            foreach (var unit in vehicles) unit();
            aircraft();
            paintCombat(effects);
            board();
        };
    }

    V mapPoint(V point)
    {
        V p = screen(point);
        return v(p.x + 320, 180 - p.y);
    }
}
