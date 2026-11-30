import type { ReactNode } from "react";
import Link from "next/link";

import { TERMS_SIMULATION_SENTENCE } from "~/lib/public-copy";
import { type NoteSlug } from "~/lib/writing";

import { quorumFloorRows } from "./quorum-table";

export { noteBySlug, noteCanonical, notes } from "~/lib/writing";

function FollowLink({ href, children }: { href: string; children: string }) {
  if (href.startsWith("/")) {
    return (
      <Link className="underline underline-offset-4" href={href}>
        {children}
      </Link>
    );
  }
  return (
    <a className="underline underline-offset-4" href={href}>
      {children}
    </a>
  );
}

function Sources({
  items,
}: {
  items: readonly { label: string; href: string }[];
}) {
  return (
    <section className="space-y-2 border-t border-black/30 pt-5">
      <h2 className="text-xl font-bold tracking-[-0.015em]">Sources</h2>
      <ul className="text-muted-foreground space-y-1 text-sm">
        {items.map((item) => (
          <li key={item.href}>
            <FollowLink href={item.href}>{item.label}</FollowLink>
          </li>
        ))}
      </ul>
    </section>
  );
}

const solutionarySources = [
  { label: "ArdaNova homepage", href: "https://ardanova.com/" },
  {
    label: "Pattern: two records, one agreement",
    href: "https://ardanova.com/patterns/two-records-one-agreement",
  },
  {
    label: "AZOA workflow safeguards",
    href: "https://azoa.ardanova.com/workflows",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const ecologySources = [
  { label: "ArdaNova homepage", href: "https://ardanova.com/" },
  {
    label: "ICA Statement on the Cooperative Identity (1995)",
    href: "https://ica.coop/en/cooperatives/cooperative-identity",
  },
  {
    label: "Pattern: keeping partner commons aligned without a gatekeeper",
    href: "https://ardanova.com/patterns/reconciling-two-ledgers-without-a-central-custodian",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const ownershipSources = [
  { label: "ArdaNova homepage", href: "https://ardanova.com/" },
  { label: "PrimusNeo", href: "https://primusneo.com" },
  {
    label: "Pattern: decisions on informal channels without monitoring",
    href: "https://ardanova.com/patterns/informal-channels",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const coalitionDriftSources = [
  { label: "ArdaNova pattern library", href: "https://ardanova.com/patterns" },
  {
    label: "Keeping partner commons aligned without a central gatekeeper",
    href: "https://ardanova.com/patterns/reconciling-two-ledgers-without-a-central-custodian",
  },
  {
    label: "AZOA workflow specifications",
    href: "https://azoa.ardanova.com/workflows",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const governanceSplitSources = [
  { label: "ArdaNova homepage", href: "https://ardanova.com/" },
  {
    label: "Pattern: two records, one agreement",
    href: "https://ardanova.com/patterns/two-records-one-agreement",
  },
  {
    label: "ICA Statement on the Cooperative Identity (1995)",
    href: "https://ica.coop/en/cooperatives/cooperative-identity",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const recordSources = [
  { label: "ArdaNova homepage", href: "https://ardanova.com/" },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
  { label: "PrimusNeo", href: "https://primusneo.com" },
  { label: "AZOA", href: "https://azoa.ardanova.com" },
  { label: "AZOA Workflows", href: "https://azoa.ardanova.com/workflows" },
] as const;

const agreementSources = [
  { label: "ArdaNova homepage", href: "https://ardanova.com/" },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
  { label: "PrimusNeo", href: "https://primusneo.com" },
] as const;

const quorumSources = [
  {
    label: "Pattern: records of resolutions",
    href: "https://ardanova.com/patterns/records-of-resolutions",
  },
  {
    label: "Pattern: what belongs in the minutes",
    href: "https://ardanova.com/patterns/what-belongs-in-the-minutes",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const oneVoteSources = [
  {
    label: "ICA Statement on the Cooperative Identity (1995)",
    href: "https://ica.coop/en/cooperatives/cooperative-identity",
  },
  {
    label: "Pattern: two records, one agreement",
    href: "https://ardanova.com/patterns/two-records-one-agreement",
  },
  { label: "ArdaNova terms of use", href: "https://ardanova.com/terms" },
] as const;

const bodies: Record<NoteSlug, () => ReactNode> = {
  "why-a-quorum-needs-a-floor": () => (
    <>
      <p className="text-lg leading-relaxed">
        Picture the annual meeting of a small allotment society. The treasurer
        arrives early with the minute book, and nobody else turns up. Can she
        pass next year&apos;s rules by herself? Everyone knows she cannot, yet
        few groups have written down the number that stops her. A quorum written
        only as a percentage can quietly let her. That is an illustration, not a
        real group. This note gives you one sentence to take to your own bylaws,
        and shows how ArdaNova counts it.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        How a percentage alone fails a small group
      </h2>
      <p>
        Most groups write their quorum as a percentage: a tenth of members, a
        quarter, half. The rule reads well and then meets arithmetic. Suppose a
        mutual-aid network has nine members and sets quorum at ten percent. Ten
        percent of nine is 0.9, and rounding up gives one. One person is now a
        quorum. If that person also proposes the motion, votes for it and closes
        the meeting, the group has decided something and nobody else knew there
        was a vote. The rule meant to protect the group&apos;s decisions let one
        member produce a decision alone, and nobody can point to the moment it
        happened.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        The fix: a percentage and a floor
      </h2>
      <p>
        Keep your percentage, round it up, and add a floor: whatever the
        percentage says, no decision stands on fewer than two people. In bylaw
        words:
      </p>
      <p className="border-l-2 border-black/40 pl-4">
        A vote is quorate when at least X percent of all members on the register
        when voting closes, rounded up to a whole person, and never fewer than
        two members (or every member, if the group has fewer than two), have
        voted.
      </p>
      <p>
        This is a suggestion, not legal wording. Quorum and amendment rules can
        be fixed by your articles or the law where you are registered, so take
        it to whoever advises your group.
      </p>
      <p>
        Two is the smallest number that is more than one person acting alone. It
        does not make a decision wise. It makes sure a decision needed somebody
        besides its author.
      </p>
      <p>
        The treasurer comparison has limits. A real meeting counts people in the
        room, and the room can see who is there. A written quorum counts
        ballots, and nobody sees the empty chairs unless the record shows them.
        A real general meeting also sits under articles of association and the
        law of wherever the group is registered, while an ArdaNova vote is a
        record inside a project, not a legal resolution. A floor in your bylaws
        is only as strong as your bylaws.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        What happens in a very small group
      </h2>
      <p>
        A floor can be larger than the group, so the sentence above names the
        exception: with fewer than two members, every member must vote. Here is
        what that gives at a 50 percent quorum.
      </p>
      <table className="w-full max-w-md border-collapse text-left text-sm">
        <caption className="text-muted-foreground pb-2 text-left">
          Ballots needed at 50 percent quorum
        </caption>
        <thead>
          <tr className="border-b border-black/40">
            <th className="py-1 pr-4 font-semibold" scope="col">
              Members
            </th>
            <th className="py-1 font-semibold" scope="col">
              Ballots needed
            </th>
          </tr>
        </thead>
        <tbody>
          {quorumFloorRows.map((row) => (
            <tr className="border-b border-black/15" key={row.members}>
              <td className="py-1 pr-4">{row.members}</td>
              <td className="py-1">{row.ballots}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <p>
        A committee of two needs both members. A group of one needs its one
        member. For what a single member&apos;s decision is worth on the record,
        read the pattern on{" "}
        <FollowLink href="/patterns/sole-member-decisions">
          sole-member decisions
        </FollowLink>
        .
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        How ArdaNova counts it
      </h2>
      <p>
        ArdaNova is a project workspace where members record decisions as
        proposals and vote on them. Every proposal states a quorum between 1 and
        100 percent. When the vote is counted, the server works out how many
        ballots that needs: the percentage of eligible members, rounded up, but
        never fewer than two. The minimum is set to two ballots. The reason is
        the one above: one percent of forty members rounds up to one ballot, and
        a single ballot is always available: the proposer&apos;s own.
      </p>
      <p>
        Suppose a project has 40 eligible members. A proposal with 25 percent
        quorum needs 10 ballots. A proposal with 1 percent rounds up to 1, and
        the floor lifts it to 2.
      </p>
      <p>
        If the group has fewer than two members, the number needed drops to the
        whole membership. If it has no eligible members, quorum is never
        reached.
      </p>
      <p>
        A missed quorum is not a pass. A vote that closes without enough ballots
        is recorded as expired. A vote with enough ballots where no option gets
        the share of ballots cast that the proposal required (its threshold) is
        recorded as rejected, and so is a tie. Only a vote with both enough
        ballots and a clear winner is recorded as passed.
      </p>
      <p>
        Eligible means a member with an active membership in that project, and
        each of them gets one ballot per proposal. A second ballot from the same
        member is refused.
      </p>
      <p>
        ArdaNova counts the register when voting closes, so adding or removing
        members during an open vote changes the number needed. Ballots already
        cast stay counted. A floor guards the count, and the count is only as
        honest as the list it is taken against, so ask who may change your
        register and when.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        What a floor does not do
      </h2>
      <p>
        Two friends can still carry a motion in a group of forty if the
        percentage is low. The floor stops one person, not two. If your group
        has faced that, raise the percentage and keep the floor. The floor is a
        minimum, not a replacement for a quorum you chose with care.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Questions to ask of any platform, or your own spreadsheet
      </h2>
      <ul className="list-disc space-y-2 pl-5">
        <li>Can one member be the whole quorum, and who decides that?</li>
        <li>Is the percentage rounded up, down, or to the nearest whole?</li>
        <li>
          What does the record say when quorum was missed: passed, failed, or
          lapsed?
        </li>
        <li>
          Who can add or remove people from the list quorum is counted against?
        </li>
        <li>
          Can you see how many ballots were needed, not just how many came in?
        </li>
      </ul>
      <p>
        If you keep minutes, the patterns on{" "}
        <FollowLink href="/patterns/records-of-resolutions">
          records of resolutions
        </FollowLink>{" "}
        and{" "}
        <FollowLink href="/patterns/what-belongs-in-the-minutes">
          what belongs in the minutes
        </FollowLink>{" "}
        cover how to write the count down. More essays are on the{" "}
        <FollowLink href="/notes">notes page</FollowLink>.
      </p>
      <Sources items={quorumSources} />
    </>
  ),

  "one-member-one-vote-in-how-ardanova-counts": () => (
    <>
      <p className="text-lg leading-relaxed">
        Imagine a housing co-op general meeting. However long you have attended
        and whatever you have done for the building, you raise one hand, and the
        hand does not get heavier. This note looks at how one project workspace,
        ArdaNova, applies that rule to its ballots, who decides which members
        may vote, and one leftover field that still has to be tidied. The
        meeting is a comparison, not a claim that the two are the same thing.
      </p>
      <p>
        First, the Terms of use say it in one line: &quot;
        {TERMS_SIMULATION_SENTENCE}&quot; Nothing here depends on money. It is
        about votes. The rest of the Terms are at{" "}
        <FollowLink href="/terms">/terms</FollowLink>.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Two ledgers, kept apart
      </h2>
      <p>
        A group that governs shared resources keeps two kinds of record. One
        says who did and gave what. The other says who decides. When they merge
        into one number, whoever gives most decides most, and the group has
        changed its nature without a vote. The International Cooperative
        Alliance states the voting side of the rule this way: &quot;In primary
        cooperatives members have equal voting rights (one member, one
        vote)&quot;. You can write that into any set of bylaws, with or without
        software.
      </p>
      <p>
        A rule like that is easy to state and easy to erode. It erodes when a
        system adds a place to store a weight and promises to use it only for
        special cases. The useful test is whether anyone can set a weight at
        all, and who. Everything below is that test applied to one platform.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        How a ballot is weighed
      </h2>
      <p>
        When a member votes, ArdaNova records the ballot with a weight of one.
        The server sets the weight. The member&apos;s request does not, and the
        server does not look up the member&apos;s XP, level or tier.
      </p>
      <p>
        If a request names a different voter or a different weight, ArdaNova
        throws both away and uses the signed-in member and a weight of one.
      </p>
      <p>
        Only confirmed members of the project can vote, and a second ballot from
        the same member on the same proposal is refused.
      </p>
      <p>
        To count a vote, ArdaNova counts ballots for each option. The pass mark
        is a share of the ballots cast, not of all members. The result is
        recorded as passed, rejected or expired.
      </p>
      <p>
        An example: a proposal has two options, and ten members vote, six for
        one and four for the other. The record shows 6 and 4. It would show the
        same if the six were brand-new members and the four had done most of the
        work.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Who counts as a member
      </h2>
      <p>
        On ArdaNova a person first joins a project, then someone who manages the
        project confirms them as a member, and only confirmed members can vote.
        Nothing a person gives or does, and no badge or level, triggers that
        step. The person who manages the project does it by hand, and can also
        withdraw it. As the software works, a person&apos;s identity check must
        be complete before they can be confirmed.
      </p>
      <p>
        That means the vote is only as fair as the list of confirmed members,
        and a group should decide in its own rules who may keep that list.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        The leftover field
      </h2>
      <p>
        ArdaNova&apos;s member records still carry a field called voting power.
        It is always 0 for members added through the product, any request to
        change it is refused, and nothing uses it. Two other fields in the data
        ArdaNova sends to other software are also called voting power, but they
        hold the number of ballots, not a weight.
      </p>
      <p>
        Think of a line from an earlier draft of the rules that was never struck
        out of the book. Nobody applies it, but nothing stops someone from
        reading it later. That is why it should go, and why the field names
        should say what they hold. The comparison breaks in one place: this is a
        column, not a rule. Removing it and renaming the fields has not been
        done yet.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        What is shown but never counted at the ballot
      </h2>
      <p>
        ArdaNova does keep score of other things. People accumulate XP and
        levels, the people page shows a level and a tier from Bronze to Diamond
        next to a member&apos;s name, and there are leaderboards. None of it
        feeds a ballot. A Diamond member and a brand-new member each hold one
        vote.
      </p>
      <p>
        Recognition and voice are separate. You should still know the
        recognition exists.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Where the meeting comparison breaks
      </h2>
      <p>
        A co-op general meeting runs under articles of association and legal
        force. An ArdaNova vote is a record inside a project.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        A line for your own rules, and questions for any platform
      </h2>
      <p>
        A suggestion to take to whoever advises your group, not legal wording:
        &quot;A badge, level or record of contribution may be shown; none adds
        to a member&apos;s vote.&quot;
      </p>
      <ul className="list-disc space-y-2 pl-5">
        <li>
          Is a ballot&apos;s weight fixed by the system, or a field somebody can
          set?
        </li>
        <li>Does the voter come from the sign-in, or from the request?</li>
        <li>
          Do the field names in the data say what they hold? A field called
          voting power should not hold a head count.
        </li>
        <li>
          What does the platform show about members, and what does it count at
          the ballot? Ask for both lists.
        </li>
        <li>Who confirms members, and who can withdraw that?</li>
        <li>
          Which old fields are still in the data, and who is tidying them?
        </li>
      </ul>
      <p>
        For the wider case for keeping the two records apart, read{" "}
        <FollowLink href="/notes/separating-contribution-ledgers-from-governance-votes">
          Separating shared value from democratic voice
        </FollowLink>{" "}
        and the pattern{" "}
        <FollowLink href="/patterns/two-records-one-agreement">
          two records, one agreement
        </FollowLink>
        . The companion note on quorum is{" "}
        <FollowLink href="/notes/why-a-quorum-needs-a-floor">
          why a quorum needs a floor
        </FollowLink>
        .
      </p>
      <Sources items={oneVoteSources} />
    </>
  ),

  "solutionary-thinking-in-practice": () => (
    <>
      <p className="text-lg leading-relaxed">
        Most online feeds are astonishingly good at making real-world harm feel
        both urgent and untouchable. You read six alarming threads before
        breakfast—soil erosion in a farm valley, clinic closures two towns over,
        housing cooperatives priced out by speculative landlords—feel a burst of
        grief or anger, share one commentary clip, and end the evening slightly
        more exhausted than before.
      </p>
      <p>
        Notice what the software rewarded: reaction speed, moral posture, and
        the performance of concern. Notice what it never asked for: who lives
        closest to the problem, what root structures hold it in place, what
        small intervention might improve life without pushing fresh harm
        elsewhere, and who is willing to build and steward a testable answer
        over the next six months.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Why symptom-chasing exhausts good communities
      </h2>
      <p>
        When groups jump straight from outrage to improvisation, three traps
        catch them quickly. First, <strong>heroic bandages</strong> treat the
        loudest visible symptom while leaving the upstream cause untouched—food
        drives run every November while municipal zoning keeps neighborhoods
        food-bare. Second, <strong>unaccounted side effects</strong> solve one
        group&apos;s crunch by offloading stress onto neighboring workers or
        ecosystems. Third, <strong>unshared memory</strong> leaves volunteers
        reinventing last year&apos;s failed attempt because nobody wrote down
        what was tested and learned.
      </p>
      <p>
        Solutionary thinking takes a quieter, steadier route. Rather than
        treating awareness as an end in itself or pitching a miracle app,
        solutionary practice keeps asking:{" "}
        <em>how do we do the most good and the least downstream harm</em> with
        the people directly affected in the room from day one?
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Living inside the loop: Discover, Define, Iterate
      </h2>
      <p>
        Across ArdaNova, shared projects don&apos;t move down a conveyor belt
        toward predetermined hype milestones. They turn around a three-beat
        inquiry loop:
      </p>
      <ul className="list-disc space-y-2 pl-5">
        <li>
          <strong>Discover a problem:</strong> Gather lived field notes, open
          questions, and testimony from the neighbors, practitioners, or guilds
          navigating the fracture right now. Resist rushing to software before
          the human reality is legible.
        </li>
        <li>
          <strong>Define a solution:</strong> Shape a hypothesis others can
          examine without guesswork—what concrete shift is proposed, which
          skills and community funds it takes, who steers decisions, and under
          what documented terms contributors share in outcomes.
        </li>
        <li>
          <strong>Iterate—or stop honestly:</strong> Put the proposal to the
          test in public, log what actually happened beside what was decided,
          and treat changing course (or pausing a path that fails its people) as
          real progress rather than defeat.
        </li>
      </ul>
      <p>
        Read alongside{" "}
        <FollowLink href="/notes/social-ecology-and-shared-stewardship">
          social ecology for builders
        </FollowLink>{" "}
        and our{" "}
        <FollowLink href="/patterns/decision-logs">
          decision memory patterns
        </FollowLink>
        , solutionary work stops resembling a doom-scrolling timeline and begins
        feeling like a workshop where neighbors actually finish what they start.
      </p>
      <Sources items={solutionarySources} />
    </>
  ),

  "social-ecology-and-shared-stewardship": () => (
    <>
      <p className="text-lg leading-relaxed">
        Software culture talks endlessly about scale—bigger audiences, faster
        growth, frictionless onboarding—and almost never talks about ecology.
        Yet human communities fail for the exact same reason monoculture farms
        fail: when you strip away diversity, local feedback loops, and mutual
        stewardship in favor of a single central bottleneck, the whole system
        grows brittle overnight.
      </p>
      <p>
        Social-ecology thinkers in the tradition of Murray Bookchin argue that
        the way human beings treat the living world mirrors the way we organize
        power among ourselves. Extract from workers and neighbors, concentrate
        decisions in an unaccountable tower, and every tool built on top
        reproduces that imbalance. Organize around mutual aid, skilled guilds,
        and federated commons—where small autonomous groups cooperate openly
        without handing authority to one landlord—and resilience stops needing
        constant heroics.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        How living commons stay balanced without a single boss
      </h2>
      <p>
        Healthy ecosystems rely on interlocking niches rather than rigid ladders
        of command. A watershed alliance needs hydrologists, municipal policy
        readers, soil growers, storytellers, and tool librarians working
        together across different rhythms. None of those guilds wants to flatten
        its craft into someone else&apos;s company org chart, yet every guild
        depends on honoring shared agreements across boundaries.
      </p>
      <p>
        That is why ArdaNova organizes work around shared problems, skilled
        guilds, and transparent covenants rather than top-down feeds. Local
        sponsors can back a specific watershed remediation, tool library, or
        neighborhood micro-grid under clear terms. In ArdaNova&apos;s simulated
        economy, any shares are bookkeeping, not legal ownership. Craftsfolk and
        researchers can contribute effort without surrendering autonomy to an
        opaque intermediary.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Protecting democracy from capital capture inside the commons
      </h2>
      <p>
        Cooperatives have long separated financial shares from governance voice
        so that capital does not decide mutual aid. When whoever brings the
        largest check automatically wins every assembly vote, stewardship turns
        into absentee landlordism within a season.
      </p>
      <p>
        Keeping{" "}
        <FollowLink href="/notes/separating-contribution-ledgers-from-governance-votes">
          shared economic value separate from democratic voice
        </FollowLink>{" "}
        gives social ecology an institutional spine. In the simulated economy,
        contributors and community sponsors record agreed economic outcomes
        (Record A) as bookkeeping, not legal ownership, while collective
        decisions honor <em>one member, one voice</em> (Record B)—making sure
        the people living with the consequences stay at the steering wheel.
        Explore how federated groups reconcile shared commitments in{" "}
        <FollowLink href="/patterns/reconciling-two-ledgers-without-a-central-custodian">
          keeping partner commons aligned without a gatekeeper
        </FollowLink>
        .
      </p>
      <Sources items={ecologySources} />
    </>
  ),

  "ownership-without-surveillance": () => (
    <>
      <p className="text-lg leading-relaxed">
        Every modern social platform makes an unspoken bargain with you: show up
        to connect or solve problems together, and in exchange every hesitation,
        private message, dwelling second, and social tie becomes raw material
        for targeted profiling. When communities ask for shared ownership tools,
        too many platforms swap in an equally hollow bargain—replacing
        surveillance ads with opaque streak points or gamified badges that
        pretend users &quot;own&quot; what they build while the database holds
        zero enforceable rights.
      </p>
      <p>
        ArdaNova stands on a plain rejection of both traps: technology for
        ownership, never for surveillance.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        What non-surveillance collaboration feels like day to day
      </h2>
      <p>
        Respecting privacy in a shared project does not mean hiding
        accountability. It means collecting and surfacing only the context a
        group explicitly agreed to track for its shared task—nothing covert, and
        nothing scraped from private conversation threads to score productivity.
      </p>
      <p>
        Consider our pattern on{" "}
        <FollowLink href="/patterns/informal-channels">
          informal conversations and shared memory
        </FollowLink>
        : when neighbors work out a logistical compromise on a porch or over
        group chat, they voluntarily copy the agreed decision—date,
        participants, and terms—into the common project log. Nobody installs
        workplace spying bots or archives private banter. Trust comes from
        voluntary clarity, not monitoring.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Real ownership names the instrument, the state, and the contract
      </h2>
      <p>
        Just as honesty forbids pretending surveillance keeps communities safe,
        honesty also forbids waving &quot;ownership&quot; around as vague hype.
        A balance in an app is bookkeeping memory, not legal title on its own.
        As we unpack in{" "}
        <FollowLink href="/notes/a-record-is-not-a-right">
          A record is not a right
        </FollowLink>
        , true shared ownership always points to three plain facts:
      </p>
      <ul className="list-disc space-y-2 pl-5">
        <li>
          <strong>What is held:</strong> whether a person holds a membership
          credential with participation voice, a project unit share under clear
          utility terms, or a separately executed ownership agreement.
        </li>
        <li>
          <strong>What state it has reached:</strong> distinguishing a draft
          proposal or pending contribution from confirmed and reconciled terms.
        </li>
        <li>
          <strong>Which written agreement governs it:</strong> readable terms
          under applicable law that stay intact even if software interfaces
          change years from now.
        </li>
      </ul>
      <p>
        When stewardship memory stays accountable and documented rights remain
        legible, communities gain durable agency without handing over their data
        or trusting empty slogans.
      </p>
      <Sources items={ownershipSources} />
    </>
  ),

  "why-shared-work-breaks-between-orgs": () => (
    <>
      <p className="text-lg leading-relaxed">
        When two neighborhood guilds, a cooperative workshop, and a group of
        civic sponsors rally around a concrete problem, nobody starts expecting
        a dispute over notebooks. Week one feels vibrant: clear enthusiasm, a
        shared problem brief, and generous offers of time and materials. Yet by
        month two, meetings stall on quiet confusion—not because anyone stopped
        caring, but because three groups kept three incompatible memories of
        what was agreed.
      </p>
      <p>
        Shared projects rarely fracture from malice. They fray when nobody keeps
        a shared commons where commitments, work contributions, and mutual
        agreements point back to clear, dated community decisions.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Three silent ways coalition memory unravels
      </h2>
      <p>
        First, <strong>choices stay locked in side rooms</strong>. Two stewards
        settle a boundary change during a quick phone call, update their local
        notes, and forget to inform the partner guild. Weeks later, neighbors on
        opposite sides act from conflicting promises.
      </p>
      <p>
        Second, <strong>charters get tidied in place</strong>. Trying to make a
        document look neat by overwriting last month&apos;s clause erases why
        the community adapted its plan—forcing every newcomer to guess what
        compromises actually passed.
      </p>
      <p>
        Third, <strong>money starts impersonating governance voice</strong>.
        Unless economic shares (Record A) stay plainly apart from democratic
        voting (Record B), whoever controls the largest spreadsheet quietly
        assumes veto authority over collective direction.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Building mutual accountability without forcing everyone under one boss
      </h2>
      <p>
        Keeping autonomous groups aligned starts with everyday stewardship
        habits: tie contributions back to named agreements, publish corrections
        as open forward entries rather than quiet erasures, and pair split
        bookkeeping with idempotent safeguards like those described in{" "}
        <FollowLink href="https://azoa.ardanova.com/workflows">
          AZOA workflows
        </FollowLink>
        . Explore the full patterns in{" "}
        <FollowLink href="/patterns/reconciling-two-ledgers-without-a-central-custodian">
          keeping partner commons aligned without a gatekeeper
        </FollowLink>{" "}
        and{" "}
        <FollowLink href="/patterns/append-only-amendments-and-retractions">
          open revisions beat silent edits
        </FollowLink>
        .
      </p>
      <Sources items={coalitionDriftSources} />
    </>
  ),

  "separating-contribution-ledgers-from-governance-votes": () => (
    <>
      <p className="text-lg leading-relaxed">
        Imagine a regional food cooperative deciding how to expand its shared
        cold-storage barn. Some neighbors contributed seasonal carpentry hours;
        local families contributed upfront funds so lumber could be bought
        before frost. Now imagine both contributions collapse into a single
        &quot;point balance&quot; that also determines how many votes each
        person holds in Saturday&apos;s assembly.
      </p>
      <p>
        Within a single season, economic generosity silently turns into unequal
        political power. Those with surplus savings outvote those stewarding the
        work every day—and if a majority assembly suddenly tries to rewrite
        agreed work compensation retroactively, builders lose faith in keeping
        honest books at all.
      </p>
      <h2 className="pt-2 text-xl font-bold tracking-[-0.015em]">
        Two planes that honor different kinds of fairness
      </h2>
      <p>
        ArdaNova protects shared initiatives by refusing to fold economic value
        and civic governance into a single score:
      </p>
      <ul className="list-disc space-y-2 pl-5">
        <li>
          <strong>Record A (Stewardship, work &amp; shared value):</strong>{" "}
          Captures skills contributed, material funds, agreed valuation shares,
          and settlement state transparently across participants.
        </li>
        <li>
          <strong>Record B (Community voice &amp; governance):</strong> Captures
          proposals, open questions, quorum standards, delegated roles, and
          democratic decisions without weighting voices by money.
        </li>
      </ul>
      <p>
        Primary cooperatives have long kept this boundary: equality of voice (
        <em>one member, one vote</em>) guarantees that community capital serves
        the mission rather than buying control of it. Read how this pattern
        works in{" "}
        <FollowLink href="/patterns/two-records-one-agreement">
          Two records, one agreement
        </FollowLink>{" "}
        and{" "}
        <FollowLink href="/patterns/decision-logs">decision logs</FollowLink>.
      </p>
      <Sources items={governanceSplitSources} />
    </>
  ),

  "a-record-is-not-a-right": () => (
    <>
      <p className="text-lg leading-relaxed">
        People pouring evenings, craft, or savings into a shared civic project
        naturally want one durable assurance: that their contribution is honored
        and the terms everyone shook hands on won&apos;t evaporate six months
        later. Software makes it dangerously tempting to fake that assurance—put
        a shiny percentage badge beside someone&apos;s name and act as though
        the interface itself settles ownership.
      </p>
      <p>
        Honest stewardship refuses that shortcut. A database entry is memory,
        not an enforceable right on its own, unless a readable covenant under
        real law stands behind it. ArdaNova keeps coordination tools and legal
        clarity cleanly separated: helping communities document proposals,
        effort, agreed shares, and collective decisions while stating plainly
        where workspace records stop and signed agreements govern.
      </p>
      <p>
        Even inside the{" "}
        <FollowLink href="https://primusneo.com">PrimusNeo</FollowLink> tooling
        stack alongside companion workflow engine{" "}
        <FollowLink href="https://azoa.ardanova.com/workflows">AZOA</FollowLink>
        , workspace tallies stay strictly inside project bookkeeping—they never
        claim to transfer legal title automatically or override executed
        agreements.
      </p>
      <p>
        Naming that limit openly protects the commons. When{" "}
        <FollowLink href="/patterns/a-record-is-not-a-right">
          stewardship memory stays honest about what it proves
        </FollowLink>
        , nobody gets misled by unbacked software scores—and every co-steward
        can inspect the real agreement holding their shared work together.
      </p>
      <Sources items={recordSources} />
    </>
  ),

  "two-records-one-agreement": () => (
    <>
      <p className="text-lg leading-relaxed">
        Every genuine cooperative venture tracks two completely different kinds
        of truth: what stewardship work and funds went into building something
        valuable, and how a community of equals governs its future. Compress
        both into one leaderboard number and neither truth survives intact.
      </p>
      <p>
        ArdaNova, built within the{" "}
        <FollowLink href="https://primusneo.com">PrimusNeo</FollowLink>{" "}
        ecosystem, separates those two planes intentionally.{" "}
        <strong>Record A</strong> documents work contributed, agreed value
        allocations, and shared economic interests. <strong>Record B</strong>{" "}
        documents proposals, assembly rules, delegated responsibilities, and
        democratic decisions—kept cleanly apart from financial balances.
      </p>
      <p>
        Neither record replaces readable community agreements under real law.
        The site terms published by Escherbridge, LLC in Boise, Idaho are
        governed by Idaho law. Instead, separating shared value from shared
        voice keeps power transparent across seasons—and ensures a community can
        even log an honest decision to pause or stop an effort when reality
        calls for a different path. Explore the architecture in{" "}
        <FollowLink href="/patterns/two-records-one-agreement">
          Two records, one agreement
        </FollowLink>
        .
      </p>
      <Sources items={agreementSources} />
    </>
  ),
};

export function NoteBody({ slug }: { slug: NoteSlug }) {
  const Body = bodies[slug];
  return <Body />;
}
