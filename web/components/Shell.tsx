"use client";
import { useState, createContext, useContext } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import {
  Users,
  ShieldCheck,
  KeyRound,
  Mail,
  PanelLeftClose,
  PanelLeftOpen,
  LogOut,
  UserRound,
  Monitor,
  Boxes,
  Building2,
  UsersRound,
  MapPin,
  BriefcaseBusiness,
  Handshake,
  Layers,
  Link2,
  Router,
  Radio,
  Activity,
  ScanLine,
  ClipboardCheck,
  Gamepad2,
} from "lucide-react";
import { api, type Me } from "../lib/api";
import { ErrorState } from "./Ui";
import { TableStateProvider } from "./TableState";
const IdentityContext = createContext<Me | null>(null);
export const useIdentity = () => {
  const me = useContext(IdentityContext);
  if (!me) throw Error("Missing identity");
  return me;
};
export default function Shell({
  me,
  children,
}: {
  me: Me;
  children: React.ReactNode;
}) {
  const [collapsed, setCollapsed] = useState(false),
    [error, setError] = useState("");
  const path = usePathname();
  const entries = [
    { href: "/profile", text: "Profile", icon: UserRound },
    { href: "/sessions", text: "Sessions", icon: Monitor },
    ...(me.permissions.includes("identity.manage")
      ? [
          { href: "/users", text: "Users", icon: Users },
          { href: "/roles", text: "Roles", icon: ShieldCheck },
          { href: "/services", text: "Service accounts", icon: KeyRound },
          { href: "/email", text: "Email", icon: Mail },
          { href: "/gateways", text: "Gateways", icon: Router },
          ...(!me.isPartner
            ? [
                {
                  href: "/channels",
                  text: "Observation channels",
                  icon: Radio,
                },
                {
                  href: "/telemetry-retention",
                  text: "Telemetry retention",
                  icon: Activity,
                },
              ]
            : []),
          { href: "/workspace", text: "Workspace", icon: Building2 },
          { href: "/teams", text: "Teams", icon: UsersRound },
          { href: "/team-members", text: "Team memberships", icon: Link2 },
          { href: "/customers", text: "Customers", icon: BriefcaseBusiness },
          { href: "/sites", text: "Sites", icon: MapPin },
          { href: "/locations", text: "Locations", icon: Layers },
          { href: "/partners", text: "Service partners", icon: Handshake },
          {
            href: "/partner-accounts",
            text: "Partner accounts",
            icon: UsersRound,
          },
          { href: "/partner-sites", text: "Partner site grants", icon: Link2 },
          {
            href: "/core-bindings",
            text: "CorePlatform bindings",
            icon: Link2,
          },
        ]
      : []),
    ...(me.permissions.includes("registry.read")
      ? [
          { href: "/assets", text: "Assets", icon: Boxes },
          ...(!me.isPartner
            ? [
                { href: "/fleet", text: "Fleet monitoring", icon: Activity },
                {
                  href: "/equipment-profiles",
                  text: "Equipment profiles",
                  icon: ClipboardCheck,
                },
                {
                  href: "/retrofit-projects",
                  text: "Retrofit projects",
                  icon: ClipboardCheck,
                },
                {
                  href: "/component-inventory",
                  text: "Components",
                  icon: ClipboardCheck,
                },
                {
                  href: "/retrofit-bom",
                  text: "Retrofit BOM",
                  icon: ClipboardCheck,
                },
                {
                  href: "/commissioning-checklists",
                  text: "Inspection & commissioning",
                  icon: ClipboardCheck,
                },
                {
                  href: "/robot-models",
                  text: "Robot models",
                  icon: ClipboardCheck,
                },
                {
                  href: "/firmware-artifacts",
                  text: "Firmware artifacts",
                  icon: ClipboardCheck,
                },
                {
                  href: "/validation-test-cases",
                  text: "Validation test cases",
                  icon: ClipboardCheck,
                },
                {
                  href: "/validation-evidence",
                  text: "Validation evidence",
                  icon: ClipboardCheck,
                },
                {
                  href: "/retrofit-handover",
                  text: "Handover",
                  icon: ClipboardCheck,
                },
                {
                  href: "/advisory-rules",
                  text: "Advisory rules",
                  icon: Activity,
                },
                {
                  href: "/advisory-events",
                  text: "Advisory events",
                  icon: Activity,
                },
                {
                  href: "/observations",
                  text: "Telemetry history",
                  icon: Activity,
                },
                {
                  href: "/external-references",
                  text: "External asset references",
                  icon: Link2,
                },
                {
                  href: "/simvora",
                  text: "Simulation catalog",
                  icon: ScanLine,
                },
                {
                  href: "/controller-training",
                  text: "Controller training",
                  icon: Gamepad2,
                },
              ]
            : []),
        ]
      : []),
  ];
  async function logout() {
    try {
      await api("identity/logout", "POST");
      // eslint-disable-next-line @next/next/no-location-assign-relative-destination -- full reload discards authenticated client state
      window.location.assign("/login");
    } catch (e) {
      setError((e as Error).message);
    }
  }
  return (
    <IdentityContext.Provider value={me}>
      <TableStateProvider
        key={me.organizationId + ":" + me.workspaceId + ":" + me.actorId}
      >
        <div className="min-h-dvh flex flex-col md:flex-row">
          <aside
            className={`bg-[#132738] text-white shrink-0 md:sticky md:top-0 md:h-dvh md:overflow-y-auto ${collapsed ? "md:w-[64px]" : "md:w-[226px]"}`}
          >
            <div className="flex items-center justify-between gap-2 px-3 py-4 border-b border-white/15">
              <Link href="/profile" className="flex items-center gap-2 min-w-0">
                <span className="grid place-items-center w-8 h-8 shrink-0 rounded-md bg-[#17818c] font-bold">
                  AF
                </span>
                {!collapsed && (
                  <span className="text-lg font-semibold">AxonForge</span>
                )}
              </Link>
              <button
                className="p-1"
                aria-label={
                  collapsed ? "Expand navigation" : "Collapse navigation"
                }
                onClick={() => setCollapsed(!collapsed)}
              >
                {collapsed ? (
                  <PanelLeftOpen size={18} />
                ) : (
                  <PanelLeftClose size={18} />
                )}
              </button>
            </div>
            <nav
              aria-label="Main navigation"
              className="flex flex-wrap md:flex-col gap-1 p-2"
            >
              {entries.map(({ href, text, icon: Icon }) => (
                <Link
                  aria-label={text}
                  title={text}
                  aria-current={path === href ? "page" : undefined}
                  key={href}
                  href={href}
                  className={`flex items-center gap-3 px-3 py-2 rounded-md text-sm ${path === href ? "bg-[#285163] text-white" : "text-slate-200 hover:bg-white/10"}`}
                >
                  <Icon size={18} />
                  {!collapsed && text}
                </Link>
              ))}
            </nav>
          </aside>
          <div className="min-w-0 flex-1">
            <header className="h-[60px] flex items-center justify-between px-4 sm:px-6 bg-white border-b border-line">
              <span className="font-medium text-muted">
                Workspace administration
              </span>
              <div className="flex items-center gap-3 min-w-0">
                <span className="truncate max-w-32 sm:max-w-52">
                  {me.displayName}
                </span>
                <button
                  onClick={logout}
                  className="icon-btn"
                  title="Sign out"
                  aria-label="Sign out"
                >
                  <LogOut size={18} />
                </button>
              </div>
            </header>
            <main className="p-3 sm:p-6 max-w-[1800px] mx-auto">
              {error && <ErrorState error={error} />}
              {children}
            </main>
          </div>
        </div>
      </TableStateProvider>
    </IdentityContext.Provider>
  );
}
