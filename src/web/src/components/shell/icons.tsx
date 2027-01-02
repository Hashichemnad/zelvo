import {
  Activity, BadgeCheck, Building, Building2, Cable, Gauge, HardDrive, Inbox, LayoutDashboard, Smile, UsersRound, Blocks, Bot, BookOpen, Bug, ChartColumn, ClipboardList, CreditCard, FileCheck, FileStack, GitPullRequestArrow, Headset,
  HeartPulse, House, LayoutGrid, Laptop, LifeBuoy, ListChecks, Megaphone, MessageSquareText, MessagesSquare, ScreenShare, Network, NotebookPen,
  Radio, ScrollText, SearchCode, Timer, Settings, ShieldCheck, Siren, Ticket, TrendingUp, Wrench, type LucideIcon,
} from "lucide-react";
import type { NavIcon } from "@/lib/navigation";

/** Lucide icons (ISC) for the navigation's entries; decorative, the label always names the entry. */
export const navIcons: Record<NavIcon, LucideIcon> = {
  home: House,
  catalog: LayoutGrid,
  report: Wrench,
  tickets: Ticket,
  contact: MessageSquareText,
  approvals: BadgeCheck,
  workspace: Headset,
  incidents: Siren,
  chats: MessagesSquare,
  cobrowse: ScreenShare,
  time: Timer,
  voice: Megaphone,
  records: FileStack,
  apps: Blocks,
  tasks: ListChecks,
  aiApprovals: Bot,
  requests: ClipboardList,
  payments: CreditCard,
  help: LifeBuoy,
  knowledge: BookOpen,
  knownErrors: SearchCode,
  problems: Bug,
  changes: GitPullRequestArrow,
  reviews: NotebookPen,
  events: Activity,
  runbooks: ScrollText,
  statusPage: Radio,
  cmdb: Network,
  assets: Laptop,
  reports: ChartColumn,
  evidence: FileCheck,
  improvement: TrendingUp,
  wellbeing: HeartPulse,
  settings: Settings,
  privacy: ShieldCheck,
  clients: Building,
  adminHome: LayoutDashboard,
  organisation: Building2,
  peopleAccess: UsersRound,
  serviceDesk: Wrench,
  catalogForms: LayoutGrid,
  channels: Inbox,
  operations: Gauge,
  experience: Smile,
  platform: Cable,
  installation: HardDrive,
};

export function NavIconOf({ icon, className = "size-5" }: { icon: NavIcon; className?: string }) {
  const Icon = navIcons[icon];
  return <Icon aria-hidden="true" focusable="false" className={`shrink-0 ${className}`} />;
}
