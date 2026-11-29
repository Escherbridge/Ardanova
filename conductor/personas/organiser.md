---
type: persona
name: The co-op organiser
role: Organiser of a co-op, mutual-aid group or tenants' association
product: ArdaNova
status: hypothesis
---

# The co-op organiser

**Situation.** Runs, or is trying to start, a small member-run group: a food co-op, a mutual-aid
network, a tenants' union. Holds it together with a spreadsheet, a group chat and a paper sign-in
sheet. Has seen a group stall over a decision nobody could later find.

**Job to be done.** "Help me run fair decisions and keep a record the next person can follow,
without me becoming the bottleneck."

**Knows deeply from elsewhere (metaphor material).** Housing co-op general meetings, motions and
seconders, quorum counts at an AGM, the minute book, credit-union "one member, one vote", the
treasurer's tin, union branch meetings.

**Vocabulary.** motion, seconder, quorum, AGM, minutes, member, mandate, standing order, "the
committee". Avoid with them: token, DAO, stake, web3, "community" as a marketing noun.

**Fears and distrust.** A rich or loud member buying the outcome; tools that vanish with the data;
software that decides for the group; anything that reads as a pitch.

**What would make them share a piece.** It is useful at the next meeting whether or not anyone signs
up: a quorum rule that resists capture, a minutes checklist, a clear "what we decided" format.

**Facts that matter (cite these).**
- One member one vote is fixed in the ballot path; a ballot never carries a caller-supplied weight (GOV:79-80, :435).
- Quorum is a share of eligible members rounded up, with a two-ballot floor so one member cannot manufacture a decision (GOV:83, :764-770).
- Outcomes resolve from the tally (GOV:741-742).
- Disclose: a `votingPower` column still exists (MEMBER:34). Writes are refused (`ProjectServices.cs:1873`, `ProjectsController.cs:468`), so it is effectively always 0; tallies count ballot rows (GOV:730); API fields `VotingPower`/`TotalVotingPower` are ballot counts, not weights (GOV:586, :596).

**Evidence vs hypothesis.** Evidence: governance code above; existing patterns aimed at this reader
(WRITING: `records-of-resolutions`, `what-belongs-in-the-minutes`, `decision-logs`). Hypothesis: the
person, their history, fears and sharing behaviour. No reader research exists in the repo.
