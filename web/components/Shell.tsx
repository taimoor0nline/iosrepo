"use client";
import { useState, createContext, useContext } from "react";
import Link from "next/link";
import { usePathname } from "next/navigation";
import {
  Users,
  MailPlus,
  Network,
  ShieldCheck,
  KeyRound,
  Mail,
  PanelLeftClose,
  PanelLeftOpen,
  Menu,
  X,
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
import WorkspaceSwitcher from "./WorkspaceSwitcher";
type Access = Me & { platform?: { commercial: boolean } };
const IdentityContext = createContext<Access | null>(null);
export const useIdentity = () => {
  const me = useContext(IdentityContext);
  if (!me) throw Error("Missing identity");
  return me;
};
export default function Shell({
  me,
  children,
}: {
  me: Access;
  children: React.ReactNode;
}) {
  const [collapsed, setCollapsed] = useState(false),
    [mobileOpen, setMobileOpen] = useState(false),
    [error, setError] = useState("");
  const path = usePathname();
  const entries = [
    { href: "/profile", text: "Profile", icon: UserRound },
    { href: "/sessions", text: "Sessions", icon: Monitor },
    ...(me.platform
      ? [{ href: "/organizations", text: "Organizations", icon: Network }]
      : []),
    ...(!me.isService &&
    !me.isPartner &&
    me.permissions.includes("invitations.manage")
      ? [{ href: "/invitations", text: "Invitations", icon: MailPlus }]
      : []),
    ...(me.permissions.includes("identity.manage")
      ? [
          { href: "/users", text: "Users", icon: Users },
          { href: "/roles", text: "Roles", icon: ShieldCheck },
          { href: "/services", text: "Service accounts", icon: KeyRound },
          { href: "/email", text: "Email", icon: Mail },
          { href: "/gateways", text: "Gateways", icon: Router },
          ...(!me.isPartner && !me.isService
            ? [
                {
                  href: "/edge-releases",
                  text: "Gateway releases",
                  icon: Router,
                },
              ]
            : []),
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
          ...(!me.isPartner && !me.isService
            ? [{ href: "/operations", text: "Operations", icon: Activity }]
            : []),
          { href: "/teams", text: "Teams", icon: UsersRound },
          { href: "/team-members", text: "Team memberships", icon: Link2 },
          { href: "/customers", text: "Customers", icon: BriefcaseBusiness },
          { href: "/sites", text: "Sites", icon: MapPin },
          { href: "/locations", text: "Locations", icon: Layers },
          { href: "/partners", text: "Service partners", icon: Handshake },
          {
            href: "/partner-accounts",
            text: "Restricted accounts",
            icon: UsersRound,
          },
          {
            href: "/partner-sites",
            text: "Site and asset grants",
            icon: Link2,
          },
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
                ...(!me.isService &&
                me.permissions.includes("engineering.manage")
                  ? [
                      {
                        href: "/vision-releases",
                        text: "Vision releases",
                        icon: ScanLine,
                      },
                    ]
                  : []),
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
            <div
              className={`flex items-center justify-between gap-2 px-3 py-4 border-b border-white/15 ${collapsed ? "md:flex-col md:gap-3" : ""}`}
            >
              <Link href="/profile" className="flex items-center gap-2 min-w-0">
                <span className="grid place-items-center w-8 h-8 shrink-0 rounded-md bg-[#17818c] font-bold">
                  AF
                </span>
                <span
                  className={`text-lg font-semibold ${collapsed ? "md:hidden" : ""}`}
                >
                  AxonForge
                </span>
              </Link>
              <button
                className="hidden md:inline-flex items-center justify-center h-8 w-8 shrink-0"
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
              <button
                type="button"
                className="md:hidden inline-flex items-center justify-center h-9 w-9 shrink-0 rounded-md hover:bg-white/10"
                aria-label={mobileOpen ? "Close navigation" : "Open navigation"}
                aria-expanded={mobileOpen}
                aria-controls="main-navigation"
                onClick={() => setMobileOpen((open) => !open)}
              >
                {mobileOpen ? <X size={20} /> : <Menu size={20} />}
              </button>
            </div>
            <nav
              id="main-navigation"
              aria-label="Main navigation"
              className={`${mobileOpen ? "flex" : "hidden"} md:flex flex-col gap-1 p-2 max-h-[45dvh] overflow-y-auto md:max-h-none md:overflow-visible`}
            >
              {entries.map(({ href, text, icon: Icon }) => (
                <Link
                  aria-label={text}
                  title={text}
                  aria-current={path === href ? "page" : undefined}
                  key={href}
                  href={href}
                  onClick={() => setMobileOpen(false)}
                  className={`flex items-center gap-3 px-3 py-2 rounded-md text-sm ${path === href ? "bg-[#285163] text-white" : "text-slate-200 hover:bg-white/10"}`}
                >
                  <Icon size={18} />
                  <span className={collapsed ? "md:hidden" : ""}>{text}</span>
                </Link>
              ))}
            </nav>
          </aside>
          <div className="min-w-0 flex-1">
            <header className="h-[60px] flex items-center justify-between gap-3 px-4 sm:px-6 bg-white border-b border-line">
              <WorkspaceSwitcher eligible={!me.isPartner && !me.isService} />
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
