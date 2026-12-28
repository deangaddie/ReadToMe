// PROTOTYPE, throwaway (#684), round 2: a sound direction left inside a speech, square against round brackets.
// id, voice, sound, text with {} where the direction stands, direction. * = direction added by us.
export const cases = [
  ['chuckle','Bingley','a laugh','Pickering could set you up in one: he’s lots of money. {} He’ll have to pay for all those togs.','Chuckling'],
  ['sob','Elizabeth','a sob','If the Colonel says I must, I—I’ll {} I’ll demean myself.','almost sobbing'],
  ['cough','Mr. Darcy','a cough','There were no cucumbers in the market this morning, sir. {} I went down twice.','Coughs.'], // *
  ['gasp','Jane','a gasp','Victoria. The Brighton line. {} You must forgive me.','Gasps.'], // *
  ['laugh','Mr. Bennet','a laugh','He did. {} I think it must be regarded as her property, Mrs. Pearce.','Laughs heartily.'], // *
  ['sigh','Elizabeth','a sigh','I’m glad. {} I’ve got a little of my own back, anyhow.','She sighs deeply.'], // *
];
