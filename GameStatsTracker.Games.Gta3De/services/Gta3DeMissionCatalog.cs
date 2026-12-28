using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>Symbol identities from DE METADATA; runtime offsets are limited to the supported 1.113 profile.</summary>
public static class Gta3DeMissionCatalog
{
    public static IReadOnlyList<MissionDefinition> All { get; } = Create().AsReadOnly();

    private static List<MissionDefinition> Create()
    {
        var result = new List<MissionDefinition>();
        void Strand(string id, string category, string contact, string prefix, int offset, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                var parts = names[i].Split('|');
                result.Add(new($"{id}-{i + 1}", category, contact, parts[0], parts[1],
                    $"MAIN.FLAG_{prefix}{i + 1}_PASSED", offset + i * 4));
            }
        }
        const string story = "Сюжетные миссии", phone = "Телефонные миссии";
        result.Add(new("intro", story, "Эйт-Болл (8)", "Дай мне свободу", "Give Me Liberty",
            "MAIN.FLAG_EIGHTBALL_MISSION_PASSED", 0x3F4));
        Strand("luigi", story, "Луиджи Готерелли (L)", "LUIGI_MISSION", 0x400,
            "Девочки Луиджи|Luigi's Girls", "Не гони моих девочек|Don't Spank Ma Bitch Up",
            "Отвези Мисти ко мне|Drive Misty For Me", "Сутенёр с помповым ружьём|Pump-Action Pimp", "Бал легавых|The Fuzz Ball");
        Strand("joey", story, "Джоуи Леоне (J)", "JOEY_MISSION", 0x418,
            "Последний обед Майка Липса|Mike Lips Last Lunch", "Прощай, толстяк Ли Чонг|Farewell 'Chunky' Lee Chong",
            "Ограбление фургона|Van Heist", "Шофёр Сиприани|Cipriani's Chauffeur",
            "Катафалк со скунсом|Dead Skunk in the Trunk", "Бегство|The Getaway");
        Strand("toni", story, "Тони Сиприани (T)", "TONI_MISSION", 0x434,
            "Большая стирка|Taking Out the Laundry", "Мзда|The Pick-up", "Семейный совет Сальваторе|Salvatore's Called a Meeting",
            "Переполох в Чайна-Тауне|Triads and Tribulations", "Взрыв на заводе|Blow Fish");
        string[] frankSymbols = ["1", "2", "2.1", "3", "4"];
        string[] frankNames = ["Прогулка|Chaperone", "Стрижка травы|Cutting the Grass", "Бомба на базе: часть 1|Bomb Da Base: Act I",
            "Бомба на базе: часть 2|Bomb Da Base: Act II", "Последняя просьба|Last Requests"];
        for (int i = 0; i < frankNames.Length; i++)
        {
            var names = frankNames[i].Split('|');
            result.Add(new("salvatore-" + (i + 1), story, i == 3 ? "Эйт-Болл (8)" : "Сальваторе Леоне (S)",
                names[0], names[1], "MAIN.FLAG_FRANKIE_MISSION" + frankSymbols[i] + "_PASSED", 0x44C + i * 4,
                i == 2 ? "Катсцена; отслеживается отдельно от второй части." : ""));
        }
        Strand("elburro", phone, "Эль-Бурро", "DIABLO_MISSION", 0x478,
            "Гонка|Turismo", "Смерть от мороженного|I Scream, You Scream", "Испытание огнём|Trial by Fire", "Порнокрад|Big 'n' Veiny");
        // Turismo can be replayed. The chain's MISSION1 flag is not its historical completion.
        // DE symbol index 1224 + 8-byte runtime compiler header = 0x4D0;
        // independently matches the autosplitter's Turismo address with the 1.112+ shift.
        int turismo = result.FindIndex(m => m.Id == "elburro-1");
        result[turismo] = result[turismo] with
        {
            Symbol = "MAIN.FLAG_DIABLO1_PASSED_BEFORE", RuntimeOffset = 0x4D0,
            Note = "Повторяемая гонка: статус означает, что она уже была пройдена хотя бы один раз в этом состоянии игры."
        };
        Strand("marty", "Скрытые телефонные миссии", "Марти Чонкс · 9:00–19:00", "MEAT_MISSION", 0x4A4,
            "Мошенник|The Crook", "Кража|The Thieves", "Жена|The Wife", "Любовник|Her Lover");
        Strand("asuka", story, "Асука Касэн (A)", "ASUKA_MISSION", 0x510,
            "Сайонара, Сальваторе|Sayonara Salvatore", "Под наблюдением|Under Surveillance", "Смерть папарацци|Paparazzi Purge",
            "Получка для Рэя|Payday for Ray", "Двуличный Таннер|Two-Faced Tanner");
        Strand("ray", story, "Рэй Мачовски (R)", "RAY_MISSION", 0x528,
            "Заткнуть стукача|Silence the Sneak", "Нехватка оружия|Arms Shortage", "Уничтожение улик|Evidence Dash",
            "На рыбалку|Gone Fishing", "Удар по штукатурке|Plaster Blaster", "Меченый|Marked Man");
        Strand("kenji", story, "Кэндзи Касэн (K)", "KENJI_MISSION", 0x544,
            "Освобождение Канбу|Kanbu Bust-out", "Великий автоугон|Grand Theft Auto", "Сделка|Deal Steal", "Сима|Shima", "Разборка|Smack Down");
        Strand("love", story, "Дональд Лав (D)", "LOVE_MISSION", 0x55C,
            "Освободитель|Liberator", "Убийство вакагасиры|Waka-Gashira Wipeout!", "Капля в море|A Drop in the Ocean");
        string[] love = ["Большой угон самолёта|Grand Theft Aero", "Эскорт|Escort Service", "Приманка|Decoy", "Исчезновение Лава|Love's Disappearance"];
        for (int i = 0; i < love.Length; i++)
        {
            var n = love[i].Split('|'); result.Add(new("love-" + (i + 4), story, "Дональд Лав (D)", n[0], n[1],
                $"MAIN.FLAG_LOVE_MISSION{i + 4}_PASSED", 0x594 + i * 4));
        }
        Strand("courtney", phone, "Король Куртни", "YARDIE_MISSION", 0x56C,
            "Гонка за блеском|Bling-Bling Scramble", "Езда с Узи|Uzi Rider", "Сбор бандитских машин|Gangcar Round-up", "Царствие небесное|Kingdom Come");
        Strand("asuka-suburban", story, "Асука Касэн (A) · Шорсайд-Вейл", "ASUKA_SUBURBAN_MISSION", 0x5A8,
            "Наживка|Bait", "Эспрессо на вынос|Espresso-2-Go!", "С.А.М.|S.A.M.", "Выкуп|Ransom");
        Strand("dice", phone, "Ди-Айс", "HOOD_MISSION", 0x5BC,
            "Деньги Узи|Uzi Money", "Игрушечный терминатор|Toyminator", "Заминировано|Rigged to Blow",
            "Золотая лихорадка|Bullion Run", "Драка|Rumble");
        result.Add(new("exchange", story, "Каталина", "Обмен", "The Exchange", "MAIN.FLAG_FINAL_MISSION1_PASSED", 0x470));
        Strand("offroad", "Внедорожные испытания", "Внедорожные испытания", "4X4_MISSION", 0x608,
            "Площадка Патриота|Patriot Playground", "Прогулка в парке|A Ride in the Park", "Крутой подъём|Gripped!");
        result.Add(new("mayhem", "Внедорожные испытания", "Внедорожные испытания", "Многоэтажный переполох", "Multistorey Mayhem",
            "MAIN.FLAG_MAYHEM_MISSION1_PASSED", 0x614));
        // Keep the published map/guide IDs. DE stores Casino in flag 4 and Rumpo in flag 3.
        // FLAG_RC1_PASSED starts at METADATA index 1660 (+8 for the live ScriptSpace header).
        void Rc(string id, int flag, string title, string englishTitle) =>
            result.Add(new(id, "Радиоуправляемые машинки", "RC Toyz", title, englishTitle,
                $"MAIN.FLAG_RC{flag}_PASSED", 0x684 + (flag - 1) * 4,
                "Статус прохождения: сохранение или память игры (live, поддерживаемая сборка)."));
        Rc("rc-1", 1, "Уничтожение Диабло", "Diablo Destruction");
        Rc("rc-2", 2, "Резня мафии", "Mafia Massacre");
        Rc("rc-3", 4, "Переполох в казино", "Casino Calamity");
        Rc("rc-4", 3, "Буйство Румпо", "Rumpo Rampage");
        for (int i = 1; i <= 20; i++)
            result.Add(new("jump-" + i, "Уникальные прыжки", "Уникальные прыжки", "Уникальный прыжок №" + i,
                "Unique Stunt Jump " + i, $"USJ.FLAG_USJ{i}_PASSED", 0xC80 + (i - 1) * 4,
                "Статус прохождения: сохранение или память игры (live, поддерживаемая сборка)."));
        // DE indices 3512..3588 + 8-byte runtime header. The unqualified RAMPAGE_nn fields are pickup handles.
        for (int i = 1; i <= 20; i++)
            result.Add(new("rampage-" + i, "Ярость", "Rampage", "Ярость №" + i,
                "Rampage " + i, $"RAMPAGE.RAMPAGE_{i:00}_FLAG", 0xDC0 + (i - 1) * 4));
        const string services = "Служебные задания";
        result.Add(new("taxi", services, "Такси", "Перевезти 100 пассажиров", "Taxi Driver", "MAIN.TAXI_PASSED", 0x64C, Required: 100));
        result.Add(new("paramedic", services, "Скорая помощь", "Завершить 12-й уровень", "Paramedic", null, null,
            "Лучший результат в этом прохождении.", Required: 12));
        foreach (var island in Gta3DeServiceIsland.All)
            result.Add(new($"firefighter-{island.Id}", services, "Пожарный", $"{island.Title} · потушить 20 пожаров", "Firefighter",
                island.FireSymbol, island.FireOffset + 8, Required: 20));
        foreach (var island in Gta3DeServiceIsland.All)
            result.Add(new($"vigilante-{island.Id}", services, "Полицейский", $"{island.Title} · обезвредить 20 преступников", "Vigilante",
                island.PoliceSymbol, island.PoliceOffset + 8, Required: 20));
        result.Add(new("import-export", "Дополнительные задания", "Импорт / экспорт", "Закрыть три списка транспорта", "Import / Export", null, null,
            "Гаражи Портленда и Шорсайд-Вейл (по 16 машин) и кран спецтранспорта в порту Портленда.", Required: 3));
        return result;
    }
}
