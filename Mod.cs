using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.Pathfind;
using Game.Serialization;
using Game.SceneFlow;
using Game.Simulation;

namespace RoadConstructionEvents
{
    public class Mod : IMod
    {
        public const string kModName = "RoadConstructionEvents";

        public static ILog log = LogManager.GetLogger($"{kModName}.{nameof(Mod)}").SetShowsErrorsInUI(false);

        public static Setting m_Setting;

        public void OnLoad(UpdateSystem updateSystem)
        {
            log.Info(nameof(OnLoad));

            if (GameManager.instance.modManager.TryGetExecutableAsset(this, out var asset))
                log.Info($"Current mod asset at {asset.path}");

            m_Setting = new Setting(this);
            m_Setting.RegisterInOptionsUI();
            var lm = GameManager.instance.localizationManager;
            lm.AddSource("en-US", new Locale(m_Setting, Locales.EN));
            lm.AddSource("zh-HANS", new Locale(m_Setting, Locales.ZH));
            lm.AddSource("fr-FR", new Locale(m_Setting, Locales.FR));
            lm.AddSource("de-DE", new Locale(m_Setting, Locales.DE));
            lm.AddSource("it-IT", new Locale(m_Setting, Locales.IT));
            lm.AddSource("ja-JP", new Locale(m_Setting, Locales.JA));
            lm.AddSource("ko-KR", new Locale(m_Setting, Locales.KO));
            lm.AddSource("pl-PL", new Locale(m_Setting, Locales.PL));
            lm.AddSource("ru-RU", new Locale(m_Setting, Locales.RU));
            lm.AddSource("pt-BR", new Locale(m_Setting, Locales.PT_BR));
            lm.AddSource("es-ES", new Locale(m_Setting, Locales.ES));
            lm.AddSource("zh-HANT", new Locale(m_Setting, Locales.ZH));

            AssetDatabase.global.LoadSettings(kModName, m_Setting, new Setting(this));

            updateSystem.UpdateAfter<RoadConstructionSystem, LaneDataSystem>(SystemUpdatePhase.ModificationEnd);
            updateSystem.UpdateBefore<RoadConstructionSystem, LanesModifiedSystem>(SystemUpdatePhase.ModificationEnd);
            updateSystem.UpdateBefore<PreSerialize<RoadConstructionSystem>>(SystemUpdatePhase.Serialize);
            log.Info("RoadConstructionSystem registered");
        }

        public void OnDispose()
        {
            log.Info(nameof(OnDispose));
            if (m_Setting != null)
            {
                m_Setting.UnregisterInOptionsUI();
                m_Setting = null;
            }
        }
    }
}
