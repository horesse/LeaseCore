import { useState } from "react";
import { Link } from "@tanstack/react-router";
import { useCreditAssess, useCreditGet, useCreditOpenVote, useCreditResolve, useCreditVote } from "@/api/generated/credit/credit";
import type { CreditDossier, CreditVoteChoice } from "@/api/generated/model";
import { useInvalidate } from "@/api/query";
import { ErrorBanner } from "@/components/common/error-banner";
import { Field } from "@/components/common/field";
import { Modal } from "@/components/common/modal";
import { NumberInput } from "@/components/common/number-input";
import { PageBody, PageHeader, SectionPanel } from "@/components/common/page-header";
import { Badge } from "@/components/ui/badge";
import { Button } from "@/components/ui/button";
import { Checkbox } from "@/components/ui/checkbox";
import { Input } from "@/components/ui/input";
import { SelectField } from "@/components/ui/select-field";
import { Skeleton } from "@/components/ui/skeleton";
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from "@/components/ui/table";
import { Textarea } from "@/components/ui/textarea";
import { formatDate, formatMoment, formatMoney } from "@/lib/format";
import { statusLabels } from "@/features/applications/api";

type Dialog = "assessment" | "voting" | "vote" | "resolution";
const dialogTitle: Record<Dialog, string> = {
    assessment: "Оценка кредитного риска", voting: "Открыть голосование", vote: "Голос по заявлению", resolution: "Оформить решение",
};
const voteLabels: Record<CreditVoteChoice, string> = { Approve: "Одобрить", Conditional: "Одобрить с условиями", Reject: "Отказать" };
const factors = [
    { key: "solvency", label: "Платёжеспособность" },
    { key: "paymentHistory", label: "Платёжная история" },
    { key: "collateral", label: "Обеспечение" },
    { key: "businessRisk", label: "Риск бизнеса" },
] as const;

export function DossierPage({ applicationId }: { applicationId: number }) {
    const [dialog, setDialog] = useState<Dialog | null>(null);
    const query = useCreditGet(applicationId);
    const dossier = query.data;
    const application = dossier?.application;
    return <PageBody>
        <PageHeader crumbs={[{ label: "Кредитный комитет", to: "/credit" }, { label: application?.number ?? "Заявление" }]}
            title={application?.client ?? application?.number ?? "Кредитное досье"}
            actions={dossier && <>
                {dossier.canAssess && <Button variant="outline" onClick={() => setDialog("assessment")}>Записать оценку</Button>}
                {dossier.canOpen && <Button variant="outline" onClick={() => setDialog("voting")}>{application?.closesAt ? "Продлить голосование" : "Открыть голосование"}</Button>}
                {dossier.canVote && <Button onClick={() => setDialog("vote")}>Голосовать</Button>}
                {dossier.canResolve && <Button onClick={() => setDialog("resolution")}>Оформить решение</Button>}
            </>}>
            {application && <div className="flex items-center gap-2">
                <Link to="/applications/$applicationId" params={{ applicationId: String(applicationId) }} className="mono text-primary hover:underline">{application.number}</Link>
                <span>{application.product}</span><Badge>{statusLabels[application.status]}</Badge>
            </div>}
        </PageHeader>
        <ErrorBanner error={query.error} />
        {query.isLoading && <Skeleton className="h-52" />}
        {dossier && application && <>
            <div className="grid gap-3 lg:grid-cols-4">
                {[
                    ["Финансирование", `${formatMoney(application.financing)} ${application.currency ?? ""}`],
                    ["Риск на группу", application.exposure == null ? "—" : `${formatMoney(application.exposure)} ${application.currency ?? ""}`],
                    ["Скоринг", application.score == null ? "—" : `${application.score} / 100`],
                    ["Маршрут", application.requiresVote ? "Комитет" : "Менеджер"],
                ].map(([label, amount]) => <div key={label} className="border bg-card p-3"><div className="text-xs text-muted-foreground">{label}</div>
                    <div className="mono mt-1 text-lg font-medium">{amount}</div></div>)}
            </div>
            <SectionPanel title="Оценка кредитного риска">
                {dossier.assessment ? <>
                    <dl className="grid grid-cols-2 gap-3">
                        {factors.map(({ key, label }) => <div key={key} className="border-b pb-2"><dt>{label}</dt>
                            <dd className="mono">{dossier.assessment?.[key]} / 25</dd></div>)}
                    </dl>
                    <p className="whitespace-pre-wrap">{dossier.assessment.rationale}</p>
                </> : <p className="text-sm text-muted-foreground">Оценка ещё не внесена.</p>}
                {dossier.route && <p className="text-sm text-muted-foreground">
                    Лимиты от {formatDate(dossier.route.effectiveFrom)} · менеджер до {formatMoney(dossier.route.managerLimit)} {dossier.route.currency}
                    {" · "}группа до {formatMoney(dossier.route.groupLimit)} {dossier.route.currency} · скоринг от {dossier.route.minimumScore}
                </p>}
            </SectionPanel>
            <SectionPanel title="Голосование и протокол">
                {application.closesAt && <p>{dossier.remote ? "Заочное голосование" : "Заседание"} до {formatMoment(application.closesAt)} · кворум {dossier.quorum}</p>}
                {application.protocol && <p className="font-medium">Протокол {application.protocol}</p>}
                {dossier.votes.length === 0 ? <p className="text-sm text-muted-foreground">Голосов пока нет.</p> : <Table>
                    <TableHeader><TableRow>{["Участник", "Голос", "Обоснование", "Условия", "Когда"].map((label) => <TableHead key={label}>{label}</TableHead>)}</TableRow></TableHeader>
                    <TableBody>{dossier.votes.map((vote, index) => <TableRow key={index}>
                        <TableCell>{vote.member ?? "—"}</TableCell><TableCell>{voteLabels[vote.choice]}</TableCell><TableCell>{vote.reason}</TableCell>
                        <TableCell>{vote.conditions ?? "—"}</TableCell><TableCell>{formatMoment(vote.at)}</TableCell>
                    </TableRow>)}</TableBody>
                </Table>}
            </SectionPanel>
            {dialog && <CreditDialog kind={dialog} dossier={dossier} onClose={() => setDialog(null)} />}
        </>}
    </PageBody>;
}

function CreditDialog({ kind, dossier, onClose }: { kind: Dialog; dossier: CreditDossier; onClose: () => void }) {
    const id = dossier.application.applicationId;
    const invalidate = useInvalidate();
    const options = { mutation: { onSuccess: () => { void invalidate("/api/credit", "/api/applications", "/api/deals"); onClose(); } } };
    const assess = useCreditAssess(options);
    const open = useCreditOpenVote(options);
    const vote = useCreditVote(options);
    const resolve = useCreditResolve(options);
    const command = { assessment: assess, voting: open, vote, resolution: resolve }[kind];
    const [groupExposure, setExposure] = useState<number | null>(dossier.assessment?.groupExposure ?? null);
    const [scores, setScores] = useState<Partial<Record<(typeof factors)[number]["key"], number>>>({
        solvency: dossier.assessment?.solvency, paymentHistory: dossier.assessment?.paymentHistory,
        collateral: dossier.assessment?.collateral, businessRisk: dossier.assessment?.businessRisk,
    });
    const [reason, setReason] = useState(dossier.assessment?.rationale ?? "");
    const [closesAt, setClose] = useState("");
    const [quorum, setQuorum] = useState<number | null>(dossier.route?.quorum ?? dossier.quorum ?? null);
    const [remote, setRemote] = useState(dossier.remote);
    const [choice, setChoice] = useState<CreditVoteChoice>("Approve");
    const [conditions, setConditions] = useState("");
    const [protocol, setProtocol] = useState("");
    const [verified, setVerified] = useState(false);
    const [voteReason, setVoteReason] = useState("");
    const submit = () => {
        if (kind === "assessment") {
            const { solvency, paymentHistory, collateral, businessRisk } = scores;
            if (groupExposure != null && solvency != null && paymentHistory != null && collateral != null && businessRisk != null)
                assess.mutate({ id, data: { groupExposure, solvency, paymentHistory, collateral, businessRisk, rationale: reason } });
        }
        if (kind === "voting" && closesAt) open.mutate({ id, data: { closesAt: new Date(closesAt).toISOString(), quorum, remote } });
        if (kind === "vote") vote.mutate({ id, data: { choice, reason: voteReason, conditions: choice === "Conditional" ? conditions : null } });
        if (kind === "resolution") resolve.mutate({ id, data: { protocol, conditionsVerified: verified } });
    };
    const ready = {
        assessment: !!reason.trim() && groupExposure != null && factors.every(({ key }) => scores[key] != null),
        voting: !!closesAt && quorum != null,
        vote: !!voteReason.trim() && (choice !== "Conditional" || !!conditions.trim()),
        resolution: !!protocol.trim(),
    }[kind];
    return <Modal open onClose={() => !command.isPending && onClose()} title={dialogTitle[kind]}
        footer={<><Button variant="outline" onClick={onClose} disabled={command.isPending}>Отмена</Button>
            <Button onClick={submit} disabled={!ready} pending={command.isPending}>Сохранить</Button></>}>
        <ErrorBanner error={command.error} />
        {kind === "assessment" && <>
            <Field label={`Действующий риск на группу без этой сделки, ${dossier.application.currency ?? ""}`} htmlFor="credit-exposure">
                <NumberInput id="credit-exposure" value={groupExposure} onValueChange={setExposure} />
            </Field>
            <div className="grid grid-cols-2 gap-3">
                {factors.map(({ key, label }) => <Field key={key} label={`${label} из 25`} htmlFor={`credit-${key}`}>
                    <NumberInput id={`credit-${key}`} value={scores[key]} onValueChange={(value) => setScores((current) => ({ ...current, [key]: value ?? undefined }))} />
                </Field>)}
            </div>
            <Field label="Обоснование и источники" htmlFor="credit-assessment-note"><Textarea id="credit-assessment-note" value={reason} maxLength={2000}
                onChange={(e) => setReason(e.target.value)} /></Field>
        </>}
        {kind === "voting" && <>
            <Field label="Закрывается" htmlFor="credit-closes-at"><Input id="credit-closes-at" type="datetime-local" value={closesAt} onChange={(e) => setClose(e.target.value)} /></Field>
            <Field label="Кворум" htmlFor="credit-quorum"><NumberInput id="credit-quorum" disabled={dossier.route != null || dossier.quorum != null}
                value={quorum} onValueChange={setQuorum} /></Field>
            <label className="flex items-center gap-2"><Checkbox checked={remote} onCheckedChange={setRemote} />Заочное голосование</label>
        </>}
        {kind === "vote" && <>
            <Field label="Решение" htmlFor="credit-vote"><SelectField id="credit-vote" value={choice} onChange={(value) => setChoice(value as CreditVoteChoice)}>
                {Object.entries(voteLabels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
            </SelectField></Field>
            <Field label="Обоснование" htmlFor="credit-vote-note"><Textarea id="credit-vote-note" value={voteReason} maxLength={1000} onChange={(e) => setVoteReason(e.target.value)} /></Field>
            {choice === "Conditional" && <Field label="Условия" htmlFor="credit-vote-conditions"><Textarea id="credit-vote-conditions" value={conditions}
                maxLength={1000} onChange={(e) => setConditions(e.target.value)} /></Field>}
        </>}
        {kind === "resolution" && <>
            <Field label="Номер и основание протокола" htmlFor="credit-protocol"><Input id="credit-protocol" value={protocol} maxLength={500}
                onChange={(e) => setProtocol(e.target.value)} /></Field>
            {dossier.votes.some((entry) => entry.choice === "Conditional") && <label className="flex items-center gap-2">
                <Checkbox checked={verified} onCheckedChange={setVerified} />Условия одобрения выполнены
            </label>}
        </>}
    </Modal>;
}
