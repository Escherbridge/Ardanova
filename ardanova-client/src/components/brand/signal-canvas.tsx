import { cn } from "~/lib/utils";

type SignalCanvasProps = {
  className?: string;
};

const HATCH =
  "M181.5 537.5L197.5 521.5M181.5 553.5L213.5 521.5M181.5 569.5L229.5 521.5M181.5 585.5L245.5 521.5M181.5 601.5L261.5 521.5M181.5 617.5L277.5 521.5M181.5 633.5L293.5 521.5M181.5 649.5L309.5 521.5M181.5 665.5L314.5 532.5M184.5 678.5L314.5 548.5M200.5 678.5L314.5 564.5M216.5 678.5L314.5 580.5M232.5 678.5L314.5 596.5M248.5 678.5L314.5 612.5M264.5 678.5L314.5 628.5M280.5 678.5L314.5 644.5M296.5 678.5L314.5 660.5M312.5 678.5L314.5 676.5";

const STAGES = [
  { number: "01", label: "NOTICE", x: 36 },
  { number: "02", label: "SHAPE", x: 180 },
  { number: "03", label: "AGREE", x: 324 },
  { number: "04", label: "RECORD", x: 468 },
];

/** Inline twin of public/brand/signal-canvas-v2.svg; keep the two in step. */
export function SignalCanvas({ className }: SignalCanvasProps) {
  return (
    <figure
      className={cn(
        "relative isolate aspect-[4/5] w-full overflow-hidden border border-black bg-[#131313]",
        className,
      )}
    >
      <svg
        aria-labelledby="an-signal-title an-signal-desc"
        className="absolute inset-0 size-full"
        role="img"
        viewBox="0 0 640 800"
      >
        <title id="an-signal-title">
          An abstract map of a project moving from a noticed problem to a
          recorded agreement
        </title>
        <desc id="an-signal-desc">
          The ArdaNova mark above four columns that rise in steps, labelled
          notice, shape, agree and record. A cyan line climbs from one column to
          the next.
        </desc>
        <rect fill="#131313" height="800" width="640" />
        <g stroke="#f2e8e4" strokeOpacity="0.14" strokeWidth="1">
          <path d="M32 0V713" />
          <path d="M176 0V713" />
          <path d="M320 0V713" />
          <path d="M464 0V713" />
          <path d="M608 0V713" />
          <path d="M0 48H640" />
          <path d="M0 304H640" />
        </g>
        <g transform="translate(-39.68 -80) scale(0.5)">
          <path
            d="M225.28 256H512V768H143.36ZM303.87 348.16H419.84V501.76H279.29Z"
            fill="#f2e8e4"
            fillRule="evenodd"
          />
          <path d="M419.84 256H512L747.52 768H655.36Z" fill="#f2e8e4" />
          <rect fill="#f2e8e4" height="512" width="92.16" x="655.36" y="256" />
          <rect
            fill="#ef4638"
            height="92.16"
            width="92.16"
            x="788.48"
            y="675.84"
          />
        </g>
        <g stroke="#f2e8e4" strokeWidth="2">
          <path d="M464 96H608" />
          <path d="M464 128H608" />
          <path d="M464 160H560" />
          <path d="M464 192H608" />
          <path d="M464 224H608" />
          <path d="M464 256H560" />
          <path d="M464 288H608" />
        </g>
        <rect fill="#70d7e2" height="24" width="144" x="464" y="48" />
        <path d="M0 320H640" stroke="#f2e8e4" strokeWidth="2" />
        <rect
          fill="none"
          height="85"
          stroke="#f2e8e4"
          strokeDasharray="9 7"
          strokeWidth="3"
          width="133"
          x="37.5"
          y="593.5"
        />
        <rect
          fill="none"
          height="157"
          stroke="#f2e8e4"
          strokeWidth="3"
          width="133"
          x="181.5"
          y="521.5"
        />
        <path d={HATCH} stroke="#f2e8e4" strokeOpacity="0.5" strokeWidth="2" />
        <rect fill="#70d7e2" height="232" width="136" x="324" y="448" />
        <rect fill="#ef4638" height="304" width="136" x="468" y="376" />
        <path
          d="M104 564V492H248V420H392V348H536"
          fill="none"
          stroke="#70d7e2"
          strokeLinejoin="miter"
          strokeWidth="5"
        />
        <g fill="#131313" stroke="#70d7e2" strokeWidth="5">
          <circle cx="104" cy="564" r="11" />
          <circle cx="248" cy="492" r="11" />
          <circle cx="392" cy="420" r="11" />
          <circle cx="536" cy="348" r="11" />
        </g>
        <g
          className="font-mono"
          fontSize="14"
          fontWeight="600"
          letterSpacing="1.5"
        >
          {STAGES.map((stage) => (
            <g key={stage.label}>
              <text fill="#70d7e2" x={stage.x} y="702">
                {stage.number}
              </text>
              <text fill="#f2e8e4" x={stage.x + 28} y="702">
                {stage.label}
              </text>
            </g>
          ))}
        </g>
        <rect fill="#131313" height="87" width="640" y="713" />
        <path d="M0 713H640" stroke="#f2e8e4" strokeWidth="2" />
      </svg>
      <figcaption className="absolute right-0 bottom-0 border-t border-l border-[#f2e8e4] bg-[#131313] px-3 py-2 font-mono text-xs tracking-[0.16em] text-[#f2e8e4] uppercase">
        Find it. Fund it. Build it.
      </figcaption>
    </figure>
  );
}
