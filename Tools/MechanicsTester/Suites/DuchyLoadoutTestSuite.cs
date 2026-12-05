using System;
using System.Collections.Generic;
using System.IO;

namespace DWDN_MechanicsTester.Suites
{
    public class MockClassDef
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string CharacterId { get; set; } = "";
        public List<string> AllowedHelmets { get; } = new();
        public List<string> AllowedBodyArmors { get; } = new();
        public List<string> AllowedLegs { get; } = new();
        public List<string> AllowedGloves { get; } = new();
        public List<string> AllowedCapes { get; } = new();
        public List<string> AllowedWeapons0 { get; } = new();
        public List<string> AllowedWeapons1 { get; } = new();
        public List<string> AllowedWeapons2 { get; } = new();
        public List<string> AllowedWeapons3 { get; } = new();

        public bool ValidateItem(int slotIndex, string itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return true; // Пустой слот разрешен

            List<string> pool = slotIndex switch
            {
                0 => AllowedWeapons0,
                1 => AllowedWeapons1,
                2 => AllowedWeapons2,
                3 => AllowedWeapons3,
                10 => AllowedHelmets,
                11 => AllowedBodyArmors,
                12 => AllowedLegs,
                13 => AllowedGloves,
                14 => AllowedCapes,
                _ => new List<string>()
            };

            return pool.Contains(itemId);
        }
    }

    public static class DuchyLoadoutTestSuite
    {
        public static TestSuiteResult Run(string duchyManagerPath)
        {
            var suite = new TestSuiteResult
            {
                SuiteName = "Duchy & Class Loadout Logic & Anti-Cheat",
                Description = "Проверка реестра классов DWDN_DuchyManager, корректности слотов и античит-фильтрации"
            };

            var sw = System.Diagnostics.Stopwatch.StartNew();

            RunTest(suite, "Test_DuchyManager_File_Exists", () =>
            {
                Assert.IsTrue(File.Exists(duchyManagerPath), $"Файл DWDN_DuchyManager.cs должен существовать по пути: {duchyManagerPath}");
            });

            RunTest(suite, "Test_No_Item_Prefix_In_DuchyManager", () =>
            {
                if (!File.Exists(duchyManagerPath)) return;
                string content = File.ReadAllText(duchyManagerPath);

                // В DWDN_DuchyManager.cs все строковые идентификаторы предметов должны быть без "Item."
                // "Item.xxx" ломает MBObjectManager.GetObject<ItemObject>(id)!
                int index = content.IndexOf("\"Item.");
                if (index != -1)
                {
                    string snippet = content.Substring(index, Math.Min(40, content.Length - index));
                    Assert.Fail($"Обнаружен запрещенный префикс 'Item.' в DWDN_DuchyManager: {snippet}");
                }
            });

            RunTest(suite, "Test_Engineer_Class_Definition_Structure", () =>
            {
                // Эмулируем регистрацию Инженера-Артиллериста
                var engineer = new MockClassDef
                {
                    Id = "mp_Artillerist",
                    Name = "Инженер (Осадный мастер)",
                    CharacterId = "mp_Artillerist_hero"
                };

                engineer.AllowedHelmets.AddRange(new[] { "dwdn_pikeman_kettlehad", "crossbowman_kettle_1", "Banobranny_helmet", "" });
                engineer.AllowedBodyArmors.AddRange(new[] { "Banobranny_surcoat", "crossbowman_surcoat_gambeson" });
                engineer.AllowedLegs.AddRange(new[] { "banobranyi_leg", "crossbowman_leggings" });
                engineer.AllowedGloves.AddRange(new[] { "crossbowman_mailgoves", "arch_banreich_leatherglove", "" });

                // Слот 0: Личное оружие
                engineer.AllowedWeapons0.AddRange(new[] { "dwdn_falchion", "dwdn_cleaver", "mp_vlandian_hammer", "mp_vlandian_short_sword" });
                // Слот 1: Чертежи орудий на тележке
                engineer.AllowedWeapons1.AddRange(new[] { "dwdn_blueprint_ballista", "dwdn_blueprint_onager", "dwdn_order_mangonel", "dwdn_order_ballista" });

                Assert.IsTrue(engineer.AllowedBodyArmors.Count >= 1, "Класс обязан иметь хотя бы 1 вариант брони тела");
                Assert.IsFalse(string.IsNullOrEmpty(engineer.AllowedBodyArmors[0]), "Первый элемент брони тела не может быть пустой строкой (защита от голого спавна)");
                Assert.IsTrue(engineer.AllowedWeapons1.Count >= 2, "Инженер обязан иметь выбор как минимум между двумя чертежами осадных орудий");
            });

            RunTest(suite, "Test_AntiCheat_Validation_Logic", () =>
            {
                var engineer = new MockClassDef
                {
                    Id = "mp_Artillerist"
                };
                engineer.AllowedWeapons0.AddRange(new[] { "dwdn_falchion", "dwdn_cleaver" });
                engineer.AllowedWeapons1.AddRange(new[] { "dwdn_blueprint_ballista", "dwdn_blueprint_onager" });

                // 1. Легитимный выбор
                bool legitWeapon = engineer.ValidateItem(0, "dwdn_falchion");
                bool legitBlueprint = engineer.ValidateItem(1, "dwdn_blueprint_ballista");
                Assert.IsTrue(legitWeapon, "Легитимный фальшион должен пройти валидацию");
                Assert.IsTrue(legitBlueprint, "Легитимный чертеж баллисты должен пройти валидацию");

                // 2. Читерская попытка экипировать тяжелое кавалерийское копье в слот артиллериста
                bool cheatSpear = engineer.ValidateItem(0, "mp_vlandian_heavy_lance");
                Assert.IsFalse(cheatSpear, "Нелегитимное копье чужого класса ДОЛЖНО быть отклонено античитом сервера!");

                // 3. Попытка экипировать несуществующий ID
                bool invalidItem = engineer.ValidateItem(1, "cheat_instant_kill_nuke");
                Assert.IsFalse(invalidItem, "Несуществующий предмет должен быть отвергнут");
            });

            RunTest(suite, "Test_Khorunzhiy_Class_Definition_Structure", () =>
            {
                if (!File.Exists(duchyManagerPath)) return;
                string content = File.ReadAllText(duchyManagerPath);

                // 1. Проверяем наличие класса Хорунжего в коде
                Assert.IsTrue(content.Contains("\"mp_Khorunzhiy\""), "Класс mp_Khorunzhiy должен быть объявлен в DWDN_DuchyManager.cs");
                Assert.IsTrue(content.Contains("\"mp_Khorunzhiy_hero\""), "mp_Khorunzhiy обязан ссылаться на персонажа mp_Khorunzhiy_hero");

                // 2. Проверяем позиционирование: Хорунжий должен идти сразу после Сотника (mp_Sotnik)
                int sotnikIdx = content.IndexOf("\"mp_Sotnik\"");
                int khorunzhiyIdx = content.IndexOf("\"mp_Khorunzhiy\"");
                int bannermanIdx = content.IndexOf("\"mp_Bannerman\"");
                Assert.IsTrue(sotnikIdx != -1, "mp_Sotnik должен быть найден");
                Assert.IsTrue(khorunzhiyIdx != -1, "mp_Khorunzhiy должен быть найден");
                Assert.IsTrue(bannermanIdx != -1, "mp_Bannerman должен быть найден");
                Assert.IsTrue(khorunzhiyIdx > sotnikIdx && khorunzhiyIdx < bannermanIdx, "Хорунжий обязан находиться строго между Сотником и Знаменосцем в иерархии пехоты");

                // 3. Проверяем полный сет Рюндаля
                Assert.IsTrue(content.Contains("\"baron_roondalt_vendelhelmet_1\""), "Хорунжий обязан иметь шлем Рюндаля baron_roondalt_vendelhelmet_1");
                Assert.IsTrue(content.Contains("\"run_body1\""), "Хорунжий обязан иметь доспех Рюндаля run_body1");
                Assert.IsTrue(content.Contains("\"Baron_rundal_cape\""), "Хорунжий обязан иметь плащ Рюндаля Baron_rundal_cape");
                Assert.IsTrue(content.Contains("\"rundal_leg\""), "Хорунжий обязан иметь поножи Рюндаля rundal_leg");
                Assert.IsTrue(content.Contains("\"rundal_gloves_second\""), "Хорунжий обязан иметь перчатки Рюндаля rundal_gloves_second");
                Assert.IsTrue(content.Contains("\"baldur_warpick\""), "Хорунжий обязан иметь клевец baldur_warpick в слоте 0");
                Assert.IsTrue(content.Contains("\"rundal_shield\""), "Хорунжий обязан иметь щит rundal_shield в слоте 1");
                Assert.IsFalse(content.Contains("khorunzhiy.AllowedWeaponsSlot1.AddRange(new[] { \"dwdn_banner1\" })"), "Хорунжий НЕ должен иметь знамени в слоте 1");
            });

            RunTest(suite, "Test_All_Module_Classes_And_Items_Integrity", () =>
            {
                // Поиск корневой директории модуля DWDN_TRY по SubModule.xml
                string dir = Path.GetDirectoryName(duchyManagerPath) ?? "";
                while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "SubModule.xml")))
                {
                    dir = Path.GetDirectoryName(dir) ?? "";
                }
                string moduleDataDir = Path.Combine(dir, "ModuleData");
                Assert.IsTrue(Directory.Exists(moduleDataDir), $"Каталог ModuleData обязан существовать: {moduleDataDir}");

                // 1. Проверка mpcultures.xml: культура dwdn ОБЯЗАНА иметь is_main_culture="true" для выбора фракции на карте
                string culturesPath = Path.Combine(moduleDataDir, "mpcultures.xml");
                if (File.Exists(culturesPath))
                {
                    string cultText = File.ReadAllText(culturesPath);
                    Assert.IsTrue(cultText.Contains("is_main_culture=\"true\""), "Культура dwdn ОБЯЗАНА иметь is_main_culture=\"true\", чтобы отображаться в списке фракций при настройке карты!");
                }

                // 2. Сбор всех предметов модуля и натива
                var allItems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string xmlFile in Directory.GetFiles(moduleDataDir, "*.xml", SearchOption.AllDirectories))
                {
                    try
                    {
                        var doc = new System.Xml.XmlDocument();
                        doc.Load(xmlFile);
                        foreach (System.Xml.XmlNode n in doc.SelectNodes("//Item[@id]") ?? (System.Xml.XmlNodeList)null!)
                        {
                            if (n is System.Xml.XmlElement el) allItems.Add(el.GetAttribute("id"));
                        }
                        foreach (System.Xml.XmlNode n in doc.SelectNodes("//CraftedItem[@id]") ?? (System.Xml.XmlNodeList)null!)
                        {
                            if (n is System.Xml.XmlElement el) allItems.Add(el.GetAttribute("id"));
                        }
                    }
                    catch {}
                }

                // 3. Проверка классов в mpclassdivisions.xml
                string classDivPath = Path.Combine(moduleDataDir, "mpclassdivisions.xml");
                Assert.IsTrue(File.Exists(classDivPath), "mpclassdivisions.xml обязан существовать");
                var classDoc = new System.Xml.XmlDocument();
                classDoc.Load(classDivPath);
                var divisions = classDoc.SelectNodes("//MPClassDivision");
                Assert.IsTrue(divisions != null && divisions.Count >= 16, $"Ожидается как минимум 16 классов в mpclassdivisions.xml (найдено: {divisions?.Count})");

                // Проверяем наличие mp_Khorunzhiy в mpclassdivisions.xml
                var khorunzhiyNode = classDoc.SelectSingleNode("//MPClassDivision[@id='mp_Khorunzhiy']");
                Assert.IsNotNull(khorunzhiyNode, "mp_Khorunzhiy должен быть объявлен в mpclassdivisions.xml");

                // 4. Проверка mpcharacters.xml
                string charPath = Path.Combine(moduleDataDir, "mpcharacters.xml");
                Assert.IsTrue(File.Exists(charPath), "mpcharacters.xml обязан существовать");
                var charDoc = new System.Xml.XmlDocument();
                charDoc.Load(charPath);
                var heroNode = charDoc.SelectSingleNode("//NPCCharacter[@id='mp_Khorunzhiy_hero']");
                var troopNode = charDoc.SelectSingleNode("//NPCCharacter[@id='mp_Khorunzhiy_troop']");
                Assert.IsNotNull(heroNode, "mp_Khorunzhiy_hero должен существовать в mpcharacters.xml");
                Assert.IsNotNull(troopNode, "mp_Khorunzhiy_troop должен существовать в mpcharacters.xml");
                var heroBanner = heroNode?.SelectSingleNode(".//equipment[@id='Item.dwdn_banner1']");
                Assert.IsTrue(heroBanner == null, "mp_Khorunzhiy_hero НЕ должен иметь знамени в mpcharacters.xml");
                var troopBanner = troopNode?.SelectSingleNode(".//equipment[@id='Item.dwdn_banner1']");
                Assert.IsTrue(troopBanner == null, "mp_Khorunzhiy_troop НЕ должен иметь знамени в mpcharacters.xml");

                // 5. Проверка ModuleData/dwdn_loadouts.xml (единый конфиг слотов и категорий)
                string loadoutsXmlPath = Path.Combine(moduleDataDir, "dwdn_loadouts.xml");
                Assert.IsTrue(File.Exists(loadoutsXmlPath), "ModuleData/dwdn_loadouts.xml обязан существовать");
                var loadoutsDoc = new System.Xml.XmlDocument();
                loadoutsDoc.Load(loadoutsXmlPath);
                var xmlClasses = loadoutsDoc.SelectNodes("//Class[@enabled='true']");
                Assert.IsTrue(xmlClasses != null && xmlClasses.Count >= 13, $"Ожидается >= 13 активных классов в dwdn_loadouts.xml (найдено: {xmlClasses?.Count})");
                var badItems = loadoutsDoc.SelectNodes("//Item[starts-with(@id, 'Item.')]");
                Assert.IsTrue(badItems == null || badItems.Count == 0, "В dwdn_loadouts.xml обнаружен запрещённый префикс 'Item.'!");

                // 6. Защита от регрессии при мержах: dwdn_ratay_falchion_blade обязан быть во всех 3 файлах крафта
                string cpText = File.ReadAllText(Path.Combine(moduleDataDir, "crafting_pieces.xml"));
                string ctText = File.ReadAllText(Path.Combine(moduleDataDir, "crafting_templates.xml"));
                string wdText = File.ReadAllText(Path.Combine(moduleDataDir, "weapon_descriptions.xml"));
                Assert.IsTrue(cpText.Contains("id=\"dwdn_ratay_falchion_blade\""), "dwdn_ratay_falchion_blade отсутствует в crafting_pieces.xml");
                Assert.IsTrue(ctText.Contains("piece_id=\"dwdn_ratay_falchion_blade\""), "dwdn_ratay_falchion_blade отсутствует в crafting_templates.xml");
                Assert.IsTrue(wdText.Contains("id=\"dwdn_ratay_falchion_blade\""), "dwdn_ratay_falchion_blade отсутствует в weapon_descriptions.xml (PrimaryWeapon будет null!)");
            });

            RunTest(suite, "Test_Minstrel_Class_Registration_And_Loadout", () =>
            {
                Assert.IsTrue(File.Exists(duchyManagerPath), $"DWDN_DuchyManager.cs not found: {duchyManagerPath}");
                string content = File.ReadAllText(duchyManagerPath);

                // 1. Minstrel registered in DWDN_DuchyManager fallback after mp_Bannerman
                Assert.IsTrue(content.Contains("\"mp_Minstrel\""), "Class mp_Minstrel must be registered in DWDN_DuchyManager.cs");
                Assert.IsTrue(content.Contains("\"mp_Minstrel_hero\""), "mp_Minstrel must reference mp_Minstrel_hero");
                int bannermanIdx = content.IndexOf("\"mp_Bannerman\"");
                int minstrelIdx = content.IndexOf("\"mp_Minstrel\"");
                Assert.IsTrue(bannermanIdx != -1 && minstrelIdx > bannermanIdx, "mp_Minstrel should be registered alongside support classes in banreich");

                Assert.IsTrue(content.Contains("minstrel.AllowedCapes.AddRange(new[] { \"archer_scarf\" })"), "Minstrel must use archer_scarf cape");
                Assert.IsTrue(content.Contains("minstrel.AllowedBodyArmors.AddRange(new[] { \"ratay_overcoat\" })"), "Minstrel must use ratay_overcoat body armor");
                Assert.IsTrue(content.Contains("minstrel.AllowedLegs.AddRange(new[] { \"ratay_hose\" })"), "Minstrel must use ratay_hose legs");
                Assert.IsTrue(content.Contains("minstrel.AllowedWeaponsSlot0.AddRange(new[] { \"dwdn_minstrel_lute\" })"), "Minstrel must have dwdn_minstrel_lute in Weapon0");

                string dir = Path.GetDirectoryName(duchyManagerPath) ?? "";
                while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "SubModule.xml")))
                {
                    dir = Path.GetDirectoryName(dir) ?? "";
                }
                string moduleDataDir = Path.Combine(dir, "ModuleData");

                // 2. mpclassdivisions.xml registration (no perks/buffs)
                var classDoc = new System.Xml.XmlDocument();
                classDoc.Load(Path.Combine(moduleDataDir, "mpclassdivisions.xml"));
                var divNode = classDoc.SelectSingleNode("//MPClassDivision[@id='mp_Minstrel']") as System.Xml.XmlElement;
                Assert.IsNotNull(divNode, "mp_Minstrel must exist in mpclassdivisions.xml");
                Assert.AreEqual("mp_Minstrel_hero", divNode!.GetAttribute("hero"), "mp_Minstrel hero mismatch");
                Assert.AreEqual("mp_Minstrel_troop", divNode.GetAttribute("troop"), "mp_Minstrel troop mismatch");
                Assert.IsNull(divNode.SelectSingleNode(".//Perk"), "Stage 1 mp_Minstrel must not define perks/buffs");

                // 3. mpcharacters.xml registration (hero & troop)
                var charDoc = new System.Xml.XmlDocument();
                charDoc.Load(Path.Combine(moduleDataDir, "mpcharacters.xml"));
                foreach (string charId in new[] { "mp_Minstrel_hero", "mp_Minstrel_troop" })
                {
                    var npc = charDoc.SelectSingleNode($"//NPCCharacter[@id='{charId}']") as System.Xml.XmlElement;
                    Assert.IsNotNull(npc, $"{charId} must exist in mpcharacters.xml");
                    Assert.AreEqual("Culture.dwdn", npc!.GetAttribute("culture"), $"{charId} must use Culture.dwdn");
                    Assert.AreEqual("Infantry", npc.GetAttribute("default_group"), $"{charId} must be Infantry");
                    Assert.IsNotNull(npc.SelectSingleNode(".//equipment[@slot='Cape' and @id='Item.archer_scarf']"), $"{charId} missing Cape Item.archer_scarf");
                    Assert.IsNotNull(npc.SelectSingleNode(".//equipment[@slot='Body' and @id='Item.ratay_overcoat']"), $"{charId} missing Body Item.ratay_overcoat");
                    Assert.IsNotNull(npc.SelectSingleNode(".//equipment[@slot='Leg' and @id='Item.ratay_hose']"), $"{charId} missing Leg Item.ratay_hose");
                    Assert.IsNotNull(npc.SelectSingleNode(".//equipment[@slot='Item0' and @id='Item.dwdn_minstrel_lute']"), $"{charId} missing Item0 Item.dwdn_minstrel_lute");
                    Assert.IsNull(npc.SelectSingleNode(".//equipment[@slot='Head']"), $"{charId} must have no Head equipment");
                    Assert.IsNull(npc.SelectSingleNode(".//equipment[@slot='Gloves']"), $"{charId} must have no Gloves equipment");
                    Assert.IsNull(npc.SelectSingleNode(".//equipment[@slot='Horse']"), $"{charId} must have no Horse equipment");
                }

                // 4. dwdn_loadouts.xml registration
                var loadoutsDoc = new System.Xml.XmlDocument();
                loadoutsDoc.Load(Path.Combine(moduleDataDir, "dwdn_loadouts.xml"));
                var xmlMinstrel = loadoutsDoc.SelectSingleNode("//Duchy[@id='banreich']/Class[@id='mp_Minstrel' and @enabled='true']");
                Assert.IsNotNull(xmlMinstrel, "mp_Minstrel must be enabled in banreich inside dwdn_loadouts.xml");
                Assert.IsNotNull(xmlMinstrel!.SelectSingleNode("Slot[@target='Cape']/Item[@id='archer_scarf']"), "dwdn_loadouts.xml missing archer_scarf");
                Assert.IsNotNull(xmlMinstrel.SelectSingleNode("Slot[@target='Body']/Item[@id='ratay_overcoat']"), "dwdn_loadouts.xml missing ratay_overcoat");
                Assert.IsNotNull(xmlMinstrel.SelectSingleNode("Slot[@target='Legs']/Item[@id='ratay_hose']"), "dwdn_loadouts.xml missing ratay_hose");
                Assert.IsNotNull(xmlMinstrel.SelectSingleNode("Slot[@target='Weapon0']/Item[@id='dwdn_minstrel_lute']"), "dwdn_loadouts.xml missing dwdn_minstrel_lute");
            });

            RunTest(suite, "Test_Minstrel_Lute_Item_And_Sanitization", () =>
            {
                string dir = Path.GetDirectoryName(duchyManagerPath) ?? "";
                while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "SubModule.xml")))
                {
                    dir = Path.GetDirectoryName(dir) ?? "";
                }
                string weaponXmlPath = Path.Combine(dir, "ModuleData", "mpitems", "dwdn_weapon.xml");
                Assert.IsTrue(File.Exists(weaponXmlPath), $"dwdn_weapon.xml not found: {weaponXmlPath}");

                var weaponDoc = new System.Xml.XmlDocument();
                weaponDoc.Load(weaponXmlPath);
                var lute = weaponDoc.SelectSingleNode("//Item[@id='dwdn_minstrel_lute']") as System.Xml.XmlElement;
                Assert.IsNotNull(lute, "dwdn_minstrel_lute must be declared in dwdn_weapon.xml");
                Assert.AreEqual("true", lute!.GetAttribute("multiplayer_item"), "dwdn_minstrel_lute must be multiplayer_item='true'");
                Assert.AreEqual("musical_instrument_oud", lute.GetAttribute("mesh"), "dwdn_minstrel_lute must use native mesh musical_instrument_oud");
                Assert.AreEqual("OneHandedWeapon", lute.GetAttribute("Type"), "dwdn_minstrel_lute must be OneHandedWeapon (not Banner, to prevent aura buffs)");
                Assert.IsNotNull(lute.SelectSingleNode("./ItemComponent/Weapon"), "dwdn_minstrel_lute must define ItemComponent/Weapon so PrimaryWeapon is non-null in DWDN_ServerLoadoutBehavior");

                // Verify whitelist sanitization for mp_Minstrel
                var minstrel = new MockClassDef
                {
                    Id = "mp_Minstrel",
                    Name = "Менестрель",
                    CharacterId = "mp_Minstrel_hero"
                };
                minstrel.AllowedHelmets.Add("");
                minstrel.AllowedCapes.Add("archer_scarf");
                minstrel.AllowedBodyArmors.Add("ratay_overcoat");
                minstrel.AllowedGloves.Add("");
                minstrel.AllowedLegs.Add("ratay_hose");
                minstrel.AllowedWeapons0.Add("dwdn_minstrel_lute");

                Assert.IsTrue(minstrel.ValidateItem(0, "dwdn_minstrel_lute"), "Lute must be allowed in Weapon0");
                Assert.IsTrue(minstrel.ValidateItem(10, ""), "Empty helmet slot must be allowed");
                Assert.IsTrue(minstrel.ValidateItem(11, "ratay_overcoat"), "ratay_overcoat must be allowed in Body");
                Assert.IsTrue(minstrel.ValidateItem(12, "ratay_hose"), "ratay_hose must be allowed in Legs");
                Assert.IsTrue(minstrel.ValidateItem(13, ""), "Empty gloves slot must be allowed");
                Assert.IsTrue(minstrel.ValidateItem(14, "archer_scarf"), "archer_scarf must be allowed in Cape");

                Assert.IsFalse(minstrel.ValidateItem(0, "dwdn_banner1"), "Banner must be rejected in Minstrel Weapon0");
                Assert.IsFalse(minstrel.ValidateItem(0, "mp_vlandian_heavy_lance"), "Lance must be rejected in Minstrel Weapon0");
                Assert.IsFalse(minstrel.ValidateItem(10, "ratay_kettle_bare"), "Helmet must be rejected for Minstrel");
                Assert.IsFalse(minstrel.ValidateItem(13, "plate_gauntlet"), "Gloves must be rejected for Minstrel");
            });

            RunTest(suite, "Test_Minstrel_ActionSet_Animations_Forwarded", () =>
            {
                string dir = Path.GetDirectoryName(duchyManagerPath) ?? "";
                while (!string.IsNullOrEmpty(dir) && !File.Exists(Path.Combine(dir, "SubModule.xml")))
                {
                    dir = Path.GetDirectoryName(dir) ?? "";
                }
                string moduleDataDir = Path.Combine(dir, "ModuleData");

                var mbprojDoc = new System.Xml.XmlDocument();
                mbprojDoc.Load(Path.Combine(moduleDataDir, "project.mbproj"));
                var actionSetsFile = mbprojDoc.SelectSingleNode("/base/file[@id='soln_action_sets' and @name='ModuleData/action_sets.xml']");
                Assert.IsNotNull(actionSetsFile, "project.mbproj must register <file id='soln_action_sets' name='ModuleData/action_sets.xml' .../>");

                var actionSetsDoc = new System.Xml.XmlDocument();
                actionSetsDoc.Load(Path.Combine(moduleDataDir, "action_sets.xml"));
                var warriorSet = actionSetsDoc.SelectSingleNode("/action_sets/action_set[@id='as_human_warrior']");
                Assert.IsNotNull(warriorSet, "action_sets.xml must extend as_human_warrior");

                foreach (string actionType in new[]
                {
                    "act_play_oud_stand",
                    "act_play_guitar_start",
                    "act_play_guitar_play",
                    "act_play_guitar_play_loop",
                    "act_play_guitar_end",
                    "act_play_guitar_idle",
                    "act_musician_equip_stand",
                    "act_musician_idle_stand_calm",
                    "act_musician_idle_stand_active",
                    "act_musician_idle_stand_cheerful"
                })
                {
                    Assert.IsNotNull(warriorSet!.SelectSingleNode($"action[@type='{actionType}']"), $"Missing forwarded action '{actionType}' in as_human_warrior");
                }
            });

            sw.Stop();
            suite.DurationMs = sw.Elapsed.TotalMilliseconds;
            return suite;
        }

        private static void RunTest(TestSuiteResult suite, string testName, Action testAction)
            => TestRunner.RunTest(suite, testName, testAction);
    }
}
