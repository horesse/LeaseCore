import type { CSSProperties } from "react";
import { Snowflake } from "lucide-react";
import village from "./winter-village.webp";
import "./winter-decoration.css";

const garlandLoopCount = 10;
const garlandLoopWidth = 144;
const garlandLoop = `q ${garlandLoopWidth / 4} 2.4 ${garlandLoopWidth / 2} 2.4 t ${garlandLoopWidth / 2} -2.4 `;
const garlandWire = `M 0 1.5 ${garlandLoop.repeat(garlandLoopCount)}`;
const garlandBulbs = [
    { offset: 0.18, top: 3, colors: ["#ffd289", "#b3d4ff"] },
    { offset: 0.50, top: 3.9, colors: ["#a9ebdc", "#ffd289"] },
    { offset: 0.82, top: 3, colors: ["#f3a5a4", "#a9ebdc"] },
];

export function WinterGarland() {
    return (
        <svg className="winter-garland" aria-hidden="true" focusable="false"
            viewBox={`0 0 ${garlandLoopCount * garlandLoopWidth} 9`} preserveAspectRatio="none">
            <path d={garlandWire} fill="none" stroke="#769894" vectorEffect="non-scaling-stroke" />
            {Array.from({ length: garlandLoopCount }, (_, index) => garlandBulbs.map(({ offset, top, colors }) => (
                <rect key={`${index}-${offset}`} x={(index + offset) * garlandLoopWidth - 1.8} y={top}
                    width="3.6" height="4.1" rx="1.5" style={{ color: colors[index % colors.length] }} />
            )))}
        </svg>
    );
}

const snow = [
    { x: 7, y: 33, size: 12, delay: 0.3 },
    { x: 15, y: 64, size: 3, delay: 0 },
    { x: 22, y: 14, size: 5, delay: 0.5 },
    { x: 30, y: 43, size: 10, delay: 0.1 },
    { x: 39, y: 20, size: 3, delay: 0.4 },
    { x: 55, y: 28, size: 4, delay: 0.5 },
    { x: 66, y: 12, size: 14, delay: 0 },
    { x: 77, y: 36, size: 4, delay: 0.2 },
    { x: 85, y: 19, size: 9, delay: 0.3 },
    { x: 91, y: 48, size: 15, delay: 0.1 },
    { x: 96, y: 75, size: 4, delay: 0.4 },
];

export function WinterVillage() {
    return (
        <div className="winter-village" aria-hidden="true">
            <img src={village} alt="" decoding="async" />
            {snow.map(({ x, y, size, delay }) => (
                <span className="winter-flake" key={x} style={{
                    left: `${x}%`, top: `${y}%`, width: size, height: size, "--fall-delay": `${delay}s`,
                } as CSSProperties}>
                    {size > 5 && <Snowflake size={size} />}
                </span>
            ))}
        </div>
    );
}
