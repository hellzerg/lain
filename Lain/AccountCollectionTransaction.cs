using System;
using System.Collections.Generic;

namespace Lain {
    // Builds a replacement list without mutating the live vault collection.
    internal static class AccountCollectionTransaction {
        internal static List<LainAccount> BuildCandidate(
            List<LainAccount> current, LainAccount existing, LainAccount replacement)
        {
            if (current == null) throw new ArgumentNullException("current");
            if (replacement == null) throw new ArgumentNullException("replacement");

            List<LainAccount> candidate = new List<LainAccount>(current);
            if (existing == null)
            {
                candidate.Add(replacement);
                return candidate;
            }

            int index = current.IndexOf(existing);
            if (index < 0)
                throw new InvalidOperationException("The account being edited is no longer present in the vault.");

            candidate[index] = replacement;
            return candidate;
        }
    }
}
