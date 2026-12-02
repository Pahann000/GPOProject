using NUnit.Framework;
using UnityEngine;

namespace GPOProject.Tests
{
    /// <summary>
    /// Проверки исправлений по пяти задачам: занятые зданиями клетки, производство
    /// из данных здания, пожар, случайные события и пиксельный фон.
    /// Часть тестов чистая (без сцены), часть читает реальные ассеты проекта.
    /// </summary>
    public class FixesTests
    {
        // ------------------------------------------------------------- путь вокруг зданий

        /// <summary>Пол на y = 10: ниже — камень, выше — воздух.</summary>
        private static bool FloorOnly(int x, int y) => y > 10;

        [Test]
        public void Path_AvoidsOccupiedCell()
        {
            // Клетка (5,11) занята зданием: маршрут не должен идти сквозь неё.
            bool Walkable(int x, int y) => FloorOnly(x, y) && !(x == 5 && y == 11);

            var path = GridPathfinder.FindPath(1, 11, 9, 11, Walkable, GridPathfinder.MoveRules.WalkOnly, 5000);

            Assert.IsNotNull(path, "обход рядом со зданием должен находиться");
            Assert.IsFalse(path.Exists(step => step.X == 5 && step.Y == 11),
                "маршрут не должен проходить через клетку здания");
        }

        [Test]
        public void Path_ThroughWideBuilding_DoesNotExist()
        {
            // Здание шириной 7 перекрывает проход целиком — пути быть не должно.
            bool Walkable(int x, int y) => FloorOnly(x, y) && !(x >= 2 && x <= 8 && y == 11);

            var path = GridPathfinder.FindPath(1, 11, 9, 11, Walkable, GridPathfinder.MoveRules.WalkOnly, 5000);

            Assert.IsNull(path, "сквозь здание ходить нельзя");
        }

        [Test]
        public void Path_ReturnsAfterBuildingRemoved()
        {
            bool blocked = true;
            bool Walkable(int x, int y) => FloorOnly(x, y) && !(blocked && x == 5 && y == 11);

            Assert.IsNotNull(GridPathfinder.FindPath(1, 11, 9, 11, Walkable, GridPathfinder.MoveRules.WalkOnly, 5000),
                "сначала путь есть (обход)");

            blocked = false;

            Assert.IsNotNull(GridPathfinder.FindPath(1, 11, 9, 11, Walkable, GridPathfinder.MoveRules.WalkOnly, 5000),
                "после сноса здания путь снова строится");
        }

        [Test]
        public void BuildingCell_OfUnitSizedBuilding_IsItsFloorCell()
        {
            // Здание 1x1 с центром (5.5, 11.5) занимает клетку (5, 11) — так же
            // считает Building.CellOrigin.
            var center = new Vector3(5.5f, 11.5f, 0f);
            var origin = new Vector2Int(Mathf.RoundToInt(center.x - 0.5f), Mathf.RoundToInt(center.y - 0.5f));

            Assert.AreEqual(new Vector2Int(5, 11), origin);
        }

        // ------------------------------------------------------------- производство из данных

        [Test]
        public void ProductionRecipe_WithoutOutputs_IsNotProduction()
        {
            var recipe = ProductionRecipe.Create(null, null, 5f);

            Assert.IsFalse(recipe.HasOutput);
            Assert.AreEqual("Нет производства", recipe.Describe());
        }

        [Test]
        public void ProductionRecipe_DescribesCycle()
        {
            var recipe = ProductionRecipe.Create(
                new[] { new ResourcePair(ResourceType.Rock, 2) },
                new[] { new ResourcePair(ResourceType.Minerals, 3) },
                5f);

            Assert.IsTrue(recipe.HasOutput);
            StringAssert.Contains("Rock 2", recipe.Describe());
            StringAssert.Contains("Minerals 3", recipe.Describe());
        }

        [Test]
        public void ProductionBuildings_HaveRecipesInAssets()
        {
            // Именно этой проверки не хватало: ассеты были пустыми, и здания молча не работали.
            foreach (string name in new[] { "MineData", "GreenhouseData", "PowerPlantData" })
            {
                var data = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingData>(
                    $"Assets/ScriptableObjects/BuildingData/{name}.asset");

                if (data == null) Assert.Ignore($"ассет {name} не найден — нужен полный проект");

                Assert.IsTrue(data.HasProduction, $"{name}: в данных должен быть Production с Outputs");
                Assert.Greater(data.ProductionCycleSeconds, 0f, $"{name}: цикл производства должен быть больше нуля");
            }
        }

        [Test]
        public void ProductionBuildings_DoNotCreateResourceFromNothing()
        {
            foreach (string name in new[] { "MineData", "GreenhouseData", "PowerPlantData" })
            {
                var data = UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingData>(
                    $"Assets/ScriptableObjects/BuildingData/{name}.asset");

                if (data == null) Assert.Ignore("нужен полный проект");

                Assert.IsFalse(SharesType(data.InputResources, data.OutputResources),
                    $"{name}: вход и выход не должны пересекаться по типу ресурса");
            }
        }

        private static bool SharesType(ResourcePair[] inputs, ResourcePair[] outputs)
        {
            if (inputs == null || outputs == null) return false;

            foreach (ResourcePair input in inputs)
            foreach (ResourcePair output in outputs)
                if (input.Type == output.Type) return true;

            return false;
        }

        [Test]
        public void BuildingState_OnFire_KeepsNetworkValue()
        {
            // Значения уходят по сети: сдвиг старых сломает совместимость клиента и сервера.
            Assert.AreEqual(4, (int)BuildingState.Destroyed);
            Assert.AreEqual(5, (int)BuildingState.OnFire);
        }

        // ------------------------------------------------------------- пожар

        [Test]
        public void FireDamage_IsProportionalToElapsedTime()
        {
            Assert.AreEqual(0, Building.FireDamage(8f, 0f));
            Assert.AreEqual(8, Building.FireDamage(8f, 1f));
            Assert.AreEqual(4, Building.FireDamage(8f, 0.5f));
        }

        [Test]
        public void FireDamage_HasNoNegativeValues()
        {
            Assert.AreEqual(0, Building.FireDamage(-5f, 1f));
            Assert.AreEqual(0, Building.FireDamage(8f, -1f));
        }

        // ------------------------------------------------------------- случайные события

        [Test]
        public void IncidentChance_RespectsBounds()
        {
            Assert.IsFalse(IncidentSystem.RollChance(0.9f, 0f), "нулевой шанс — событий нет");
            Assert.IsTrue(IncidentSystem.RollChance(0.1f, 1f), "100% — событие всегда");
            Assert.IsTrue(IncidentSystem.RollChance(0.2f, 0.35f));
            Assert.IsFalse(IncidentSystem.RollChance(0.5f, 0.35f));
        }

        [Test]
        public void IncidentWeight_PicksByWeight()
        {
            var heavy = ScriptableObject.CreateInstance<TestIncident>();
            var light = ScriptableObject.CreateInstance<TestIncident>();

            try
            {
                heavy.Weight = 30f;
                light.Weight = 10f;

                var incidents = new GameIncident[] { heavy, light };

                Assert.AreSame(heavy, IncidentSystem.PickByWeight(incidents, 0f));
                Assert.AreSame(heavy, IncidentSystem.PickByWeight(incidents, 0.5f));
                Assert.AreSame(light, IncidentSystem.PickByWeight(incidents, 0.9f));
            }
            finally
            {
                Object.DestroyImmediate(heavy);
                Object.DestroyImmediate(light);
            }
        }

        [Test]
        public void IncidentWeight_DoesNotStickOnZeroWeights()
        {
            var incident = ScriptableObject.CreateInstance<TestIncident>();

            try
            {
                incident.Weight = 0f;
                Assert.AreSame(incident, IncidentSystem.PickByWeight(new GameIncident[] { incident }, 0.5f));
            }
            finally
            {
                Object.DestroyImmediate(incident);
            }
        }

        [Test]
        public void FireIncident_IsLoadedFromResources()
        {
            var incident = Resources.Load<GameIncident>("Incidents/Fire");

            Assert.IsNotNull(incident, "не найден ассет ассета пожара Resources/Incidents/Fire");
            Assert.AreEqual("fire", incident.IncidentID);
            StringAssert.Contains("Пожар", incident.DisplayName);
        }

        /// <summary>Пустой инцидент для проверки выбора по весу.</summary>
        private class TestIncident : GameIncident
        {
            public override void Execute(GameKernel kernel) { }
        }

        // ------------------------------------------------------------- фон и огонь

        [Test]
        public void BackgroundSprites_ExistInResources()
        {
            foreach (string name in new[] { "mars_sky", "mars_far", "mars_near" })
            {
                Assert.IsNotNull(Resources.Load<Sprite>($"Background/{name}"),
                    $"не найден спрайт фона Resources/Background/{name}");
            }
        }

        [Test]
        public void FireSprites_ExistInResources()
        {
            for (int i = 0; i < 4; i++)
            {
                Assert.IsNotNull(Resources.Load<Sprite>($"Fire/flame_{i}"),
                    $"не найден кадр огня Resources/Fire/flame_{i}");
            }
        }
    }
}
