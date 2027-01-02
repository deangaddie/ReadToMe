// PROTOTYPE, throwaway (#733). The listening set, labelled by hand BEFORE any model was run on it.
// Numbers are the app's own: chapter index in the book, paragraph index in the chapter, item index in the paragraph.
// speakers: [name, paragraphs]. Only spoken items take a speaker. skip: quoted text nobody speaks.
// argument: paragraph numbers, or null for no argument. lines: [paragraph, item, 'E' emotional | 'N' neutral, how it should sound].
const B = '../../tools/browse/books/';
export const BOOKS = {
  pride: { file: B + 'pride-and-prejudice.epub', title: 'Pride and Prejudice', author: 'Jane Austen', gutenberg: 1342 , cast: ['Elizabeth Bennet=Elizabeth,Lizzy', 'Mr. Darcy=Darcy', 'Sir William Lucas=Sir William'] },
  heather: { file: 'books/heathers-mistress.epub', title: "Heather's Mistress", author: 'Amy Le Feuvre', gutenberg: 78661 , cast: ['Heather=Miss Heather', 'Bluebell=Miss Bluebell', 'Abigail', 'Cyril Carter=Cyril'] },
  sherlock: { file: B + 'the-adventures-of-sherlock-holmes.epub', title: 'The Adventures of Sherlock Holmes', author: 'Arthur Conan Doyle', gutenberg: 1661, narrator: 'Dr. Watson' , cast: ['Sherlock Holmes=Holmes', 'Dr. Watson=Watson'] },
};
export const SCENES = [
  { id: 'proposal', book: 'pride', chapter: 35, from: 3, to: 30, kind: 'argument that builds', name: 'Darcy’s first proposal',
    opens: 'In vain have I struggled', speakers: [['Mr. Darcy', [4, 9, 15, 18, 20, 22, 29]], ['Elizabeth Bennet', [7, 10, 12, 14, 17, 19, 21, 24, 26, 28]]],
    argument: { start: 7, peak: 28, end: 29 }, note: 'Cold at first. It climbs through Jane (12) and Wickham (21), and the worst is said quietly.',
    lines: [[4, 0, 'E', 'passion he can no longer hold back'], [9, 0, 'E', 'stung, forcing himself to sound calm'], [12, 0, 'E', 'angry accusation'], [14, 0, 'E', 'a demand, controlled fury'],
      [15, 1, 'E', 'outwardly calm, defiant underneath, bitter on the last words'],
      [20, 2, 'E', 'contempt'], [21, 2, 'E', 'indignant, her anger rising'], [26, 0, 'E', 'cold and final'], [29, 0, 'E', 'humiliated, icily polite']] },
  { id: 'ball', book: 'pride', chapter: 19, from: 8, to: 45, kind: 'quarrel under polite words', name: 'The dance at Netherfield',
    opens: 'It is your turn to say something', speakers: [['Elizabeth Bennet', [9, 11, 13, 15, 17, 18, 21, 28, 30, 32, 34, 36, 38, 40, 42, 44]], ['Mr. Darcy', [12, 14, 16, 20, 27, 29, 31, 33, 35, 37, 39, 41, 43, 45]], ['Sir William Lucas', [23]]], skip: [24],
    argument: { start: 18, peak: 21, end: 45 }, note: 'Teasing until she mentions Wickham (18). Sir William interrupts, then it rises again from 34. Nobody raises their voice.',
    lines: [[9, 0, 'N', 'light, teasing'], [12, 0, 'N', 'a dry, idle question'], [20, 0, 'E', 'stiff, holding back dislike'], [21, 0, 'E', 'pointed, a polite stab'], [27, 0, 'N', 'plain, picking up the talk again'],
      [38, 0, 'E', 'a barbed warning, sweetly said'], [43, 2, 'E', 'grave, offended, still courteous'], [45, 0, 'E', 'cold']] },
  { id: 'walk', book: 'pride', chapter: 59, from: 3, to: 23, kind: 'tenderness', name: 'Darcy asks again',
    opens: 'I am a very selfish creature', speakers: [['Elizabeth Bennet', [3, 5, 11, 13, 15, 17, 21, 23]], ['Mr. Darcy', [4, 6, 7, 10, 12, 14, 16, 18, 20, 22]]],
    argument: null, note: 'They talk about their old quarrel without having one: a trap for a model that looks for quarrel words.',
    lines: [[3, 0, 'E', 'nervous, grateful, in a rush'], [6, 2, 'E', 'quiet, a confession'], [7, 1, 'E', 'tender and afraid of the answer'], [13, 2, 'N', 'easy, good-humoured'], [14, 0, 'E', 'remorse'], [17, 0, 'E', 'ashamed, affectionate'], [21, 0, 'N', 'light, gently amused']] },
  { id: 'forbid', book: 'heather', chapter: 5, from: 40, to: 61, kind: 'argument that builds', name: 'Abigail forbids London',
    opens: 'Here she is, now for it', speakers: [['Bluebell', [41, 45, 61]], ['Heather', [42, 48, 52, 57]], ['Abigail', [44, 46, 49, 51, 54, 59]]],
    argument: { start: 44, peak: 57, end: 59 }, note: 'Dips at 51 and 52, where Abigail pleads and Heather wavers, then jumps at 54.',
    lines: [[42, 1, 'E', 'pretending not to care, heart pounding'], [44, 2, 'E', 'dry, ominous, quiet'], [49, 0, 'E', 'vehement, scolding'], [51, 0, 'E', 'pleading'], [54, 2, 'E', 'furious, laying down the law'], [57, 0, 'E', 'blazing, her first defiance'], [59, 0, 'E', 'grieved, choking up'], [61, 3, 'E', 'in tears but resolute']] },
  { id: 'cradle', book: 'heather', chapter: 22, from: 88, to: 114, kind: 'grief', name: 'Bluebell’s child',
    opens: 'It\'s the boy', speakers: [['Cyril Carter', [89]], ['Heather', [92, 94, 100, 102, 104, 109, 112]], ['Bluebell', [93, 96, 101, 103, 108, 110, 114]]],
    argument: null, note: 'Bluebell is numb and bitter, and only breaks at 110. Her bitterness is at God, not at Heather.',
    lines: [[92, 0, 'E', 'sobbing, loving'], [93, 2, 'E', 'numb and hard, bitterness underneath'], [94, 0, 'E', 'soothing, very gentle'], [100, 2, 'E', 'a tender murmur'], [101, 0, 'E', 'cold'], [108, 2, 'E', 'dreary, exhausted'], [110, 0, 'E', 'breaks down'], [114, 2, 'E', 'sobbing, begging']] },
  { id: 'morning', book: 'heather', chapter: 3, from: 3, to: 23, kind: 'ordinary calm conversation', name: 'The twins’ morning',
    opens: 'is your religion real to you', speakers: [['Bluebell', [3, 7, 10, 11, 12, 14, 17, 20, 23]], ['Heather', [6, 9, 13, 15, 18, 21]]],
    argument: null, note: 'They differ a little about religion, but it is not an argument. Heather’s longing at 18 is the warmest moment.',
    lines: [[9, 0, 'N', 'plain, a little puzzled'], [12, 0, 'N', 'thoughtful'], [13, 2, 'N', 'thinking it through'], [20, 0, 'N', 'cheerful plans'], [23, 0, 'N', 'curious']] },
  { id: 'vigil', book: 'sherlock', chapter: 12, from: 196, to: 237, kind: 'fear and whispering', name: 'The speckled band',
    opens: 'Do you know, Watson', speakers: [['Sherlock Holmes', [196, 198, 200, 202, 204, 206, 208, 210, 212, 214, 216, 218, 220, 225, 227, 229, 231, 237]], ['Dr. Watson', [197, 199, 201, 203, 205, 207, 209, 211, 213, 215, 217, 223]]],
    argument: null, note: 'Calm talk up to 216, then whispers from 223, and a shout at 237.',
    lines: [[203, 0, 'N', 'plain report'], [212, 0, 'N', 'quiet, probing'], [217, 2, 'E', 'dawning horror'], [223, 2, 'E', 'a shocked whisper'], [227, 0, 'E', 'barely breathed'], [231, 0, 'E', 'an urgent whisper'], [237, 0, 'E', 'yelling']] },
  { id: 'hat', book: 'sherlock', chapter: 11, from: 2, to: 28, kind: 'ordinary calm conversation', name: 'The blue carbuncle hat',
    opens: 'You are engaged', speakers: [['Dr. Watson', [2, 4, 6, 8, 10, 12, 14, 16, 18, 20, 22, 25, 27]], ['Sherlock Holmes', [3, 5, 7, 9, 11, 13, 15, 17, 19, 21, 23, 26, 28]]], skip: [24],
    argument: null, note: 'Friendly throughout. Talk of crime and a street fight (11) is only reported.',
    lines: [[3, 0, 'N', 'relaxed, friendly'], [7, 0, 'N', 'easy, explaining'], [12, 0, 'N', 'a plain question'], [15, 0, 'N', 'easy story'], [22, 0, 'N', 'mildly disbelieving'], [26, 0, 'N', 'a patient, teasing correction']] },
];
