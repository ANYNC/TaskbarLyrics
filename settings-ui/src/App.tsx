import { AppShell } from "@/components/AppShell";
import { NeteasePlugins } from "@/components/NeteasePlugins";
import { SettingsDialogs } from "@/components/SettingsDialogs";
import { TooltipProvider } from "@/components/ui/tooltip";
import { SettingsProvider, useSettings } from "@/context/SettingsContext";
import { AboutPage } from "@/pages/AboutPage";
import { AdvancedPage } from "@/pages/AdvancedPage";
import { DisplayAreaPage } from "@/pages/DisplayAreaPage";
import { GeneralPage } from "@/pages/GeneralPage";
import { GettingStartedPage } from "@/pages/GettingStartedPage";
import { LyricDiagnosticsPage } from "@/pages/LyricDiagnosticsPage";
import { LyricsPage } from "@/pages/LyricsPage";
import { ShortcutsPage } from "@/pages/ShortcutsPage";
import { SourcesPage } from "@/pages/SourcesPage";
import { TrackOffsetsPage } from "@/pages/TrackOffsetsPage";

function ActivePageRouter() {
  const { activePage } = useSettings();
  switch (activePage) {
    case "gettingStarted":
      return <GettingStartedPage />;
    case "sources":
      return <SourcesPage />;
    case "lyrics":
      return <LyricsPage />;
    case "displayArea":
      return <DisplayAreaPage />;
    case "shortcuts":
      return <ShortcutsPage />;
    case "trackOffsets":
      return <TrackOffsetsPage />;
    case "general":
      return <GeneralPage />;
    case "advanced":
      return <AdvancedPage />;
    case "lyricDiagnostics":
      return <LyricDiagnosticsPage />;
    case "about":
      return <AboutPage />;
  }
}

export function App() {
  return (
    <TooltipProvider>
      <SettingsProvider>
        <AppShell>
          <ActivePageRouter />
        </AppShell>
        <SettingsDialogs />
        <NeteasePlugins />
      </SettingsProvider>
    </TooltipProvider>
  );
}

export default App;
