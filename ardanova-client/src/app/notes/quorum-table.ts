/** Ballots needed at 50 percent quorum for small groups; mirrors GovernanceService.VotesNeededForQuorum. */
export const quorumFloorRows = [
  { members: 1, ballots: 1 },
  { members: 2, ballots: 2 },
  { members: 3, ballots: 2 },
  { members: 5, ballots: 3 },
  { members: 20, ballots: 10 },
] as const;
