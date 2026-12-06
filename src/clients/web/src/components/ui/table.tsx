import { Children, createContext, Fragment, isValidElement, useContext, type ComponentProps, type ReactElement, type ReactNode } from "react";
import { Table as AntTable, type TableColumnsType } from "antd";
import { cn } from "@/lib/utils";

type RowProps = ComponentProps<"tr">;
type HeaderProps = ComponentProps<"th">;
type CellProps = ComponentProps<"td">;
type Row = { key: string; element: ReactElement<RowProps>; cells: (CellProps | null)[] };

function elements<P,>(children: ReactNode): ReactElement<P>[] {
    return Children.toArray(children).flatMap((child) =>
        isValidElement<{ children?: ReactNode }>(child)
            ? child.type === Fragment ? elements<P>(child.props.children) : [child as ReactElement<P>]
            : []);
}

const HeaderCellContext = createContext<HeaderProps>({});
const TableContext = createContext<{
    headings: ReactElement<HeaderProps>[];
    extraHeaders: ReactElement<RowProps>[];
    rows: Map<string, Row>;
    tableProps: ComponentProps<"table">;
}>({ headings: [], extraHeaders: [], rows: new Map(), tableProps: {} });

function TableElement(props: ComponentProps<"table">) {
    return <table {...props} {...useContext(TableContext).tableProps} />;
}
function Header({ children, ...props }: ComponentProps<"thead">) {
    return <thead {...props}>{children}{useContext(TableContext).extraHeaders}</thead>;
}
function HeaderCell({ "data-column-index": index, ...props }: HeaderProps & { "data-column-index"?: number }) {
    const { headings } = useContext(TableContext);
    return <HeaderCellContext.Provider value={props}>{headings[index ?? 0] ?? <TableHead />}</HeaderCellContext.Provider>;
}
function BodyRow({ "data-row-key": key, children, ...props }: RowProps & { "data-row-key"?: string }) {
    const row = useContext(TableContext).rows.get(key ?? "");
    if (row && row.element.type !== TableRow) return row.element;
    return <tr {...props} data-row-key={key}>{children}</tr>;
}

function BodyCell(props: CellProps) {
    return props.scope === "row" ? <th {...props} /> : <td {...props} />;
}

const components = { table: TableElement, header: { wrapper: Header, cell: HeaderCell }, body: { row: BodyRow, cell: BodyCell } };

/** Adapts feature-composed headers, rows and cell spans to Ant Design Table. */
export function Table({ children, className, ...tableProps }: ComponentProps<"table">) {
    const sections = elements<{ children?: ReactNode }>(children);
    const headers = elements<RowProps>(sections.find((section) => section.type === TableHeader)?.props.children);
    const [heading, ...extraHeaders] = headers;
    const headings = elements<HeaderProps>(heading?.props.children);
    const body = sections.find((section) => section.type === TableBody);
    const rows: Row[] = elements<RowProps>(body?.props.children).map((element, index) => {
        const cells = element.type === TableRow
            ? elements<CellProps>(element.props.children).flatMap((cell) => [cell.props, ...Array<null>(Math.max(0, (cell.props.colSpan ?? 1) - 1)).fill(null)])
            : [];
        return { key: String(element.key ?? index), element, cells };
    });
    const rowMap = new Map(rows.map((row) => [row.key, row]));
    const columns: TableColumnsType<Row> = Array.from({ length: Math.max(headings.length, ...rows.map((row) => row.cells.length), 1) }, (_, index) => ({
        key: String(index),
        render: (_, row) => row.cells[index]?.children,
        onCell: (row) => {
            const cell = row.cells[index];
            if (cell === null) return { colSpan: 0 };
            const { children: content, ...attributes } = cell ?? {};
            return attributes;
        },
        onHeaderCell: () => ({ "data-column-index": index } as HeaderProps),
    }));

    const totals = elements<RowProps>(sections.find((section) => section.type === "tfoot")?.props.children);
    return (
        <TableContext.Provider value={{ headings, extraHeaders, rows: rowMap, tableProps }}>
            <AntTable<Row>
                className={cn("aegis-table min-w-0", className)}
                size="small"
                dataSource={rows}
                columns={columns}
                pagination={false}
                showHeader={!!heading}
                locale={{ emptyText: () => null }}
                tableLayout={className?.includes("table-fixed") ? "fixed" : undefined}
                components={components}
                onRow={({ element }) => {
                    const { children: content, ...attributes } = element.props;
                    return element.type === TableRow ? attributes : {};
                }}
                summary={totals.length ? () => (
                    <AntTable.Summary>{totals.map((row) => (
                        <AntTable.Summary.Row key={row.key} className={row.props.className}>
                            {elements<CellProps>(row.props.children).map((cell, index) => {
                                const { className: cellClass, children: content, colSpan, rowSpan } = cell.props;
                                return <AntTable.Summary.Cell key={cell.key ?? index} index={index} colSpan={colSpan} rowSpan={rowSpan} className={cellClass}>{content}</AntTable.Summary.Cell>;
                            })}
                        </AntTable.Summary.Row>
                    ))}</AntTable.Summary>
                ) : undefined}
            />
        </TableContext.Provider>
    );
}

export function TableHeader(props: ComponentProps<"thead">) { return <thead {...props} />; }
export function TableBody(props: ComponentProps<"tbody">) { return <tbody {...props} />; }

export function TableRow({ className, ...props }: RowProps) {
    return <tr className={cn("ant-table-row", className)} {...props} />;
}

export function TableHead({ className, ...props }: HeaderProps) {
    const { children, className: antClass, ...attributes } = useContext(HeaderCellContext);
    return <th {...attributes} {...props} className={cn("ant-table-cell text-left", antClass, className)} />;
}

export function TableCell({ className, ...props }: CellProps) {
    return <td {...props} className={cn("ant-table-cell", className)} />;
}
