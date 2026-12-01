import {
  Banknote, Building2, CalendarDays, Car, CircleHelp, ClipboardList, CreditCard, Diamond, Earth, FileText, Globe, GraduationCap,
  House, IdCard, KeyRound, Laptop, LifeBuoy, LockOpen, Mail, Printer, Puzzle, ScrollText, Shield, Smartphone, Stethoscope, Tag,
  Truck, User, Users, Wrench, type LucideIcon,
} from "lucide-react";

/**
 * The catalog's icon names (task C2, `iconGlyph` in lib/catalog) drawn as Lucide icons (ISC) in the
 * portal (UI redesign task U3). Decorative: the service's name always says what it is.
 */
export const serviceIcons: Record<string, LucideIcon> = {
  service: Diamond, laptop: Laptop, phone: Smartphone, software: Puzzle, access: LockOpen, key: KeyRound, email: Mail, network: Globe,
  printer: Printer, document: FileText, certificate: ScrollText, "id-card": IdCard, money: Banknote, payment: CreditCard,
  calendar: CalendarDays, building: Building2, car: Car, truck: Truck, people: Users, person: User, health: Stethoscope,
  education: GraduationCap, permit: ClipboardList, license: Tag, home: House, tools: Wrench, support: LifeBuoy, question: CircleHelp,
  shield: Shield, globe: Earth,
};

export function ServiceIconGlyph({ icon, className = "size-6" }: { icon: string | null | undefined; className?: string }) {
  const Icon = serviceIcons[icon ?? "service"] ?? Diamond;
  return <Icon aria-hidden="true" focusable="false" className={`shrink-0 ${className}`} />;
}
