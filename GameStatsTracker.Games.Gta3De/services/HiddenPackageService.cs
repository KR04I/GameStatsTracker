using GameStatsTracker.Games.Gta3De.Models;

namespace GameStatsTracker.Games.Gta3De.Services;

/// <summary>
/// Сервис для работы со спрятанными пакетами GTA III Definitive Edition.
/// </summary>
public sealed class HiddenPackageService
{
    private readonly List<HiddenPackage> _packages;

    public HiddenPackageService()
    {
        _packages = LoadPackages();
    }

    /// <summary>
    /// Получить все спрятанные пакеты.
    /// </summary>
    public IReadOnlyList<HiddenPackage> GetAllPackages()
    {
        return _packages;
    }

    /// <summary>
    /// Отметить пакет как собранный.
    /// </summary>
    public void MarkAsCollected(int packageId)
    {
        var index = _packages.FindIndex(p => p.Id == packageId);
        if (index >= 0)
        {
            var pkg = _packages[index];
            _packages[index] = pkg with { IsCollected = true };
        }
    }

    /// <summary>
    /// Сбросить все пакеты (отметить как несобранные).
    /// </summary>
    public void ResetAll()
    {
        for (int i = 0; i < _packages.Count; i++)
        {
            var pkg = _packages[i];
            _packages[i] = pkg with { IsCollected = false };
        }
    }

    /// <summary>
    /// Загрузить данные о спрятанных пакетах.
    /// Данные извлечены из mapgenie.io/grand-theft-auto-3/maps/liberty-city
    /// </summary>
    private static List<HiddenPackage> LoadPackages()
    {
        return
        [
            new(120392, "Hidden Package", "Use Baillie Station for accessing the roof with a car.", 0.65385472107042, -0.48055529594507, false),
            new(122300, "Hidden Package", "", 0.83696428408516, -0.57192206382675, false),
            new(122301, "Hidden Package", "To pick up this - use Rothwell Station to access this roof", 0.80397113229149, -0.52082061767646, false),
            new(122302, "Hidden Package", "To pick up this - jump on the roof from the road above", 0.7935866282514, -0.49588680267331, false),
            new(122303, "Hidden Package", "Located inside Capital Autos", 0.78826563258758, -0.48507213592671, false),
            new(122304, "Hidden Package", "", 0.78252624456199, -0.4374253749836, false),
            new(122305, "Hidden Package", "Located below on the ledge", 0.7793347123052, -0.42071521282247, false),
            new(122306, "Hidden Package", "", 0.78246724146577, -0.5513495206836, false),
            new(122307, "Hidden Package", "Located near bushes", 0.77542977543142, -0.53667247295334, false),
            new(122308, "Hidden Package", "Located inside bushes", 0.77019457969112, -0.522939562799, false),
            new(122309, "Hidden Package", "Between the building and the wall", 0.7782029246551, -0.49579024314986, false),
            new(122310, "Hidden Package", "Located inside a destroyed building", 0.76687430364733, -0.49913763999984, false),
            new(122311, "Hidden Package", "To pick up this - use east rooftops in Saint Mark's.", 0.76639154924241, -0.47112464904768, false),
            new(122312, "Hidden Package", "Use stairs inside the courtyard of Luigi's Sex Club 7 to access this rooftop", 0.73133270826999, -0.55332362651839, false),
            new(122313, "Hidden Package", "Use stairs inside the courtyard of Luigi's Sex Club 7 to access this rooftop.", 0.73578481032197, -0.54412364959828, false),
            new(122314, "Hidden Package", "Use alley stairs to access this rooftop", 0.73775875294153, -0.53940296173053, false),
            new(122315, "Hidden Package", "Prerequisite: Last Requests. In the subway", 0.72419860783801, -0.53931713104316, false),
            new(122316, "Hidden Package", "Located inside building", 0.73256642374029, -0.52094399928976, false),
            new(122317, "Hidden Package", "In a long alleyway full of clotheslines south of the Salvatore Mansion.", 0.74260241821364, -0.46790599822847, false),
            new(122318, "Hidden Package", "Located inside Harbour Tunnel", 0.74474800468168, -0.46533107757674, false),
            new(122319, "Hidden Package", "Use Baillie Station for accessing this roof", 0.70113339482421, -0.47664463520135, false),
            new(122320, "Hidden Package", "", 0.68080569834882, -0.5376568980617, false),
            new(122321, "Hidden Package", "Use alley stairs to access this rooftop", 0.66691621130994, -0.54663956165243, false),
            new(122322, "Hidden Package", "", 0.6648081373899, -0.53702652454223, false),
            new(122323, "Hidden Package", "", 0.66013604160513, -0.48686921596618, false),
            new(122324, "Hidden Package", "Use stairs near Les Cargo and jump to this roof", 0.6607690008768, -0.43608427047761, false),
            new(122325, "Hidden Package", "", 0.64325531014262, -0.49030244350635, false),
            new(122326, "Hidden Package", "", 0.63844909224265, -0.5028337240235, false),
            new(122327, "Hidden Package", "", 0.63304063568644, -0.5168238434479, false),
            new(122328, "Hidden Package", "Use a sand pile that's located east of this building and climb up the roof.", 0.62154146879838, -0.50523698330039, false),
            new(122329, "Hidden Package", "", 0.5971669319994, -0.43262422084848, false),
            new(122330, "Hidden Package", "Use any boat to pick this up", 0.57639699476476, -0.5363935232177, false),
            new(122331, "Hidden Package", "To enter Turtle Head Fishing Company - use Triad Fish Van or Trashmaster", 0.59880835451217, -0.52902817726121, false),
            new(122332, "Hidden Package", "Located on top of the Fort Staunton Bridge, use steel beams to get this", 0.76974413083326, -0.60828197404086, false),
            new(122333, "Hidden Package", "", 0.85977662718365, -0.68973459868985, false),
            new(122334, "Hidden Package", "Located behind the billboard", 0.81974630188392, -0.70130109786953, false),
            new(122335, "Hidden Package", "Use an Ambulance to climb there", 0.81262307753953, -0.67477941512968, false),
            new(122336, "Hidden Package", "", 0.77125663836394, -0.71607470512404, false),
            new(122337, "Hidden Package", "", 0.76396168449818, -0.67024332714487, false),
            new(122338, "Hidden Package", "Located on the second floor of the construction site.", 0.76258851541603, -0.63556551933331, false),
            new(122339, "Hidden Package", "Located on Panlantic Construction Site", 0.74868515312905, -0.63196063041892, false),
            new(122340, "Hidden Package", "Located in Colombian Hideout inside the garage. Use Cartel Cruiser to drive through the gate", 0.74745680610211, -0.69774448871772, false),
            new(122341, "Hidden Package", "Located inside the garage", 0.7307104864264, -0.65140664577419, false),
            new(122342, "Hidden Package", "Located on the second floor of Newport Multistorey Car Park", 0.72169898803271, -0.65428733825925, false),
            new(122343, "Hidden Package", "", 0.72586680827038, -0.72668552398545, false),
            new(122344, "Hidden Package", "Jump from the Shoreside Lift Bridge to get this or use any tall vehicle", 0.71461851246889, -0.70518493652472, false),
            new(122345, "Hidden Package", "Located under the upper road", 0.70585372685611, -0.72383165359574, false),
            new(122346, "Hidden Package", "", 0.7079242346243, -0.70271193981074, false),
            new(122347, "Hidden Package", "Use the bridge lifting platform to get this, only accessible when the bridge platform is raised", 0.69551726631018, -0.76717078685903, false),
            new(122348, "Hidden Package", "Located beneath the bridge", 0.66915302158266, -0.69972395897165, false),
            new(122349, "Hidden Package", "", 0.66425027543626, -0.60262262821274, false),
            new(122350, "Hidden Package", "", 0.63447728297712, -0.66631877587986, false),
            new(122351, "Hidden Package", "", 0.63138995156663, -0.6457203626629, false),
            new(122352, "Hidden Package", "", 0.62076903799503, -0.61806142330221, false),
            new(122353, "Hidden Package", "Located beneath the bridge", 0.60094327587279, -0.64106404781313, false),
            new(122354, "Hidden Package", "Behind the police station. Use a police car to open the gate.", 0.61042703700662, -0.64714193344, false),
            new(122355, "Hidden Package", "Located on top of the AMCo. Headquarters", 0.5783549079284, -0.67451119422989, false),
            new(122356, "Hidden Package", "", 0.60117393315613, -0.71301698684661, false),
            new(122357, "Hidden Package", "", 0.58505680607608, -0.69163658418265, false),
            new(122358, "Hidden Package", "Located on the second floor inside the building", 0.57561382930984, -0.68133473396492, false),
            new(122359, "Hidden Package", "Located in the Underground Parking Lot", 0.58033964113359, -0.67127108573834, false),
            new(122360, "Hidden Package", "", 0.55400700349269, -0.73824584484132, false),
            new(122361, "Hidden Package", "Located on the roof", 0.54413692756151, -0.71936309337639, false),
            new(122362, "Hidden Package", "", 0.53461014329967, -0.72760283946843, false),
            new(122363, "Hidden Package", "Located in the underground parking lot.", 0.53315108494034, -0.7131832838065, false),
            new(122364, "Hidden Package", "", 0.53414345922994, -0.75406551361093, false),
            new(122365, "Hidden Package", "Located on the pedestrian bridge", 0.5166347349812, -0.68514347076413, false),
            new(122366, "Hidden Package", "Located behind the statue", 0.52760451434551, -0.65608978271507, false),
            new(122367, "Hidden Package", "Located on Kenji's Casino roof", 0.53896585957733, -0.62381744384902, false),
            new(122368, "Hidden Package", "", 0.91882965532136, -0.94180074410059, false),
            new(122369, "Hidden Package", "", 0.927497429632, -0.92377629952119, false),
            new(122370, "Hidden Package", "", 0.90038050603091, -0.92051267624072, false),
            new(122371, "Hidden Package", "", 0.8785821383252, -0.93870878219599, false),
            new(122372, "Hidden Package", "", 0.87458257248974, -0.93902960563963, false),
            new(122373, "Hidden Package", "Located on the house porch", 0.87192213017103, -0.83998099113981, false),
            new(122374, "Hidden Package", "Located on the house porch", 0.86754526937399, -0.82770720268772, false),
            new(122375, "Hidden Package", "", 0.87076172819876, -0.85033535957442, false),
            new(122376, "Hidden Package", "To pick this up use a Cartel Cruiser and drive through the gates.", 0.87405509905906, -0.77491164207598, false),
            new(122377, "Hidden Package", "", 0.87573932994596, -0.75206995010441, false),
            new(122378, "Hidden Package", "To pick up this - complete this Stunt Jump", 0.83735048095544, -0.9178036451334, false),
            new(122379, "Hidden Package", "Located under the bridge just north of the tunnel (across from the graffiti)", 0.84010213255551, -0.85492730140453, false),
            new(122380, "Hidden Package", "To access this - jump on the roof from the back police parking lot.", 0.81219396723829, -0.93744277954099, false),
            new(122381, "Hidden Package", "", 0.81092272769889, -0.90293347835421, false),
            new(122382, "Hidden Package", "Located behind Rumpo Rampage mission", 0.82504043707637, -0.83346962928843, false),
            new(122383, "Hidden Package", "", 0.816434129195, -0.81511492650654, false),
            new(122384, "Hidden Package", "Located between apartment buildings", 0.80553738784943, -0.80446958541893, false),
            new(122385, "Hidden Package", "To pick up this - jump on the container from the road above", 0.7997014736856, -0.93431532383158, false),
            new(122386, "Hidden Package", "Behind the Hospital", 0.78065960077991, -0.9389716386803, false),
            new(122387, "Hidden Package", "Use stairs nearby and jump to this roof", 0.77473782882467, -0.87017297744833, false),
            new(122388, "Hidden Package", "", 0.77897740749425, -0.86635506590648, false),
            new(122389, "Hidden Package", "Located under the wooden ramp", 0.78063814509922, -0.84453105926681, false),
            new(122390, "Hidden Package", "", 0.70524992248166, -0.90650946362967, false),
            new(122391, "Hidden Package", "", 0.72577562048372, -0.86929116712304, false),
            new(122392, "Hidden Package", "Located under the plane wing", 0.69499042527873, -0.96108751245245, false),
            new(122393, "Hidden Package", "Located under the plane", 0.671389830834, -0.95027446746792, false),
            new(122394, "Hidden Package", "Located behind the billboard", 0.67468004209088, -0.85318541891112, false),
            new(122395, "Hidden Package", "Located at the Shoreside Terminal Station", 0.66437901281598, -0.85301220416926, false),
            new(122396, "Hidden Package", "", 0.61966403262443, -0.81406116485485, false),
            new(122397, "Hidden Package", "", 0.60996572321896, -0.99284648895252, false),
            new(122398, "Hidden Package", "", 0.64324458198098, -1.0038542747487, false)
        ];
    }
}
