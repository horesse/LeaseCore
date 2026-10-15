import * as React from "react";
import { Link, useNavigate } from "@tanstack/react-router";
import { keepPreviousData } from "@tanstack/react-query";
import { Lock, Search } from "lucide-react";
import {
    useClientDirectoryCard,
    useClientDirectoryList,
} from "@/api/generated/parties/parties";
import type { ClientCardDto } from "@/api/generated/model";
import { Badge } from "@/components/ui/badge";
import { Input } from "@/components/ui/input";
import { Skeleton } from "@/components/ui/skeleton";
import {
    Table,
    TableBody,
    TableCell,
    TableHead,
    TableHeader,
    TableRow,
} from "@/components/ui/table";
import { EmptyState } from "@/components/common/empty-state";
import { ErrorBanner } from "@/components/common/error-banner";
import { PageBody, PageHeader } from "@/components/common/page-header";
import { PAGE_SIZE, Pagination } from "@/components/common/pagination";
import { EMPTY } from "@/lib/format";
import type { PartyKind } from "@/api/generated/model";
import { cn } from "@/lib/utils";
import { initials, kindLabels } from "./api";

/** ORG-13: «пройдены» or not; the decision itself is in the full card. */
function Checks({ passed }: { passed: boolean }) {
    return passed ? (
        <Badge variant="success">Проверки пройдены</Badge>
    ) : (
        <span className="text-xs text-muted-foreground">Не пройдены</span>
    );
}

/**
 * ORG-13: every client of the company as a card, for every employee. A client of another unit shows who it is and who
 * serves it, with a lock; the full card, contracts and documents stay with the serving unit and above (ORG-4).
 */
export function ClientDirectory({
    q,
    page,
    onSearch,
}: {
    q?: string;
    page: number;
    onSearch: (patch: { q?: string; page?: number }) => void;
}) {
    const navigate = useNavigate();
    const [text, setText] = React.useState(q ?? "");
    React.useEffect(() => {
        const timer = setTimeout(
            () =>
                text !== (q ?? "") &&
                onSearch({ q: text.trim() || undefined, page: undefined }),
            300,
        );
        return () => clearTimeout(timer);
    }, [text]);
    const list = useClientDirectoryList(
        { search: q || undefined, page, pageSize: PAGE_SIZE },
        { query: { placeholderData: keepPreviousData } },
    );

    return (
        <div className="flex flex-col gap-3">
            <div className="relative max-w-sm">
                <Search
                    className="absolute top-1/2 left-2.5 size-4 -translate-y-1/2 text-muted-foreground"
                    aria-hidden
                />
                <Input
                    className="pl-8"
                    placeholder="Фамилия, название или УНП"
                    aria-label="Поиск клиента"
                    value={text}
                    onChange={(e) => setText(e.target.value)}
                />
            </div>
            <ErrorBanner error={list.error} />
            <Table className="table-fixed">
                <colgroup>
                    <col className="w-[320px]" />
                    <col className="w-[130px]" />
                    <col className="w-[180px]" />
                    <col />
                </colgroup>
                <TableHeader>
                    <TableRow>
                        <TableHead>Клиент</TableHead>
                        <TableHead>УНП</TableHead>
                        <TableHead>Проверки</TableHead>
                        <TableHead>Обслуживает</TableHead>
                    </TableRow>
                </TableHeader>
                <TableBody>
                    {list.isLoading
                        ? [0, 1, 2].map((i) => (
                              <TableRow key={i}>
                                  <TableCell colSpan={4}>
                                      <Skeleton className="h-8" />
                                  </TableCell>
                              </TableRow>
                          ))
                        : list.data?.items.map((c) => (
                              <TableRow
                                  key={c.id}
                                  className="h-[52px] cursor-pointer hover:bg-zinc-50"
                                  onClick={() =>
                                      void navigate({
                                          to: "/parties/$partyId",
                                          params: { partyId: String(c.id) },
                                      })
                                  }
                              >
                                  <TableCell>
                                      <div className="flex min-w-0 items-center gap-2.5">
                                          <PartyAvatar
                                              name={c.name}
                                              kind={c.kind}
                                          />
                                          <span className="flex min-w-0 flex-col">
                                              <span className="flex items-center gap-1.5 truncate font-medium">
                                                  {c.name}
                                                  {!c.own && (
                                                      <Lock
                                                          className="size-3.5 shrink-0 text-muted-foreground"
                                                          aria-label="Полная карточка у другого подразделения"
                                                      />
                                                  )}
                                              </span>
                                              <span className="truncate text-xs text-muted-foreground">
                                                  {[
                                                      kindLabels[c.kind],
                                                      c.viaPartner
                                                          ? "через партнёра"
                                                          : null,
                                                  ]
                                                      .filter(Boolean)
                                                      .join(" · ")}
                                              </span>
                                          </span>
                                      </div>
                                  </TableCell>
                                  <TableCell className="tabular font-mono text-xs">
                                      {c.unp ?? EMPTY}
                                  </TableCell>
                                  <TableCell>
                                      <Checks passed={c.checksPassed} />
                                  </TableCell>
                                  <TableCell className="truncate text-zinc-700">
                                      {c.unitName}
                                  </TableCell>
                              </TableRow>
                          ))}
                </TableBody>
            </Table>
            {list.data && list.data.total === 0 && (
                <EmptyState
                    title={q ? "Ничего не нашлось" : "Клиентов пока нет"}
                />
            )}
            <Pagination
                total={list.data?.total ?? 0}
                page={page}
                onPage={(n) => onSearch({ page: n > 1 ? n : undefined })}
            />
        </div>
    );
}

/** ORG-13: the client card of another unit's client, where the full card is not open to the caller. */
export function ClientCardPage({ partyId }: { partyId: number }) {
    const card = useClientDirectoryCard(partyId);
    const data: ClientCardDto | undefined = card.data;
    return (
        <PageBody>
            <PageHeader crumbs={[{ label: "Клиенты", to: "/clients" }, { label: data?.name ?? "Клиент" }]} title={data?.name ?? "Клиент"} />
                <ErrorBanner error={card.error} />
                {card.isLoading && <Skeleton className="h-32" />}
                {data && (
                    <div className="max-w-2xl rounded-lg border p-5">
                        <div className="flex items-center gap-3">
                            <PartyAvatar
                                name={data.name}
                                kind={data.kind}
                                size="lg"
                            />
                            <div className="flex min-w-0 flex-col gap-1">
                                <span className="truncate text-base font-semibold">
                                    {data.name}
                                </span>
                                <span className="text-[13px] text-muted-foreground">
                                    {[
                                        kindLabels[data.kind],
                                        data.unp ? `УНП ${data.unp}` : null,
                                        data.viaPartner
                                            ? "привёл партнёр"
                                            : null,
                                    ]
                                        .filter(Boolean)
                                        .join(" · ")}
                                </span>
                            </div>
                        </div>
                        <dl className="mt-5 grid grid-cols-[160px_1fr] gap-y-2 text-[13px]">
                            <dt className="text-muted-foreground">
                                Обслуживает
                            </dt>
                            <dd>{data.unitName}</dd>
                            <dt className="text-muted-foreground">Проверки</dt>
                            <dd>
                                <Checks passed={data.checksPassed} />
                            </dd>
                        </dl>
                        <p className="mt-5 flex items-start gap-2 rounded-md bg-zinc-50 p-3 text-[13px] text-muted-foreground">
                            <Lock
                                className="mt-0.5 size-4 shrink-0"
                                aria-hidden
                            />
                            {data.own ? (
                                <span>
                                    Вам открыта полная карточка:{" "}
                                    <Link
                                        to="/parties/$partyId"
                                        params={{ partyId: String(data.id) }}
                                        className="underline"
                                    >
                                        открыть
                                    </Link>
                                    .
                                </span>
                            ) : (
                                <span>
                                    Это визитка клиента. Реквизиты, документы,
                                    договоры и история доступны подразделению «
                                    {data.unitName}» и вышестоящим.
                                </span>
                            )}
                        </p>
                    </div>
                )}
        </PageBody>
    );
}

/** An organization gets a square, a person a circle. */
function PartyAvatar({ name, kind, size = "sm" }: { name: string; kind: PartyKind; size?: "sm" | "lg" }) {
    return (
        <span
            aria-hidden
            className={cn(
                "flex shrink-0 items-center justify-center font-semibold",
                size === "sm" ? "size-8 bg-zinc-100 text-xs text-zinc-700" : "size-12 bg-zinc-900 text-base text-zinc-50",
                kind === "Organization" ? (size === "sm" ? "rounded-lg" : "rounded-[10px]") : "rounded-full",
                kind !== "Organization" && size === "lg" && "bg-zinc-100 text-zinc-700",
            )}
        >
            {initials(name)}
        </span>
    );
}
