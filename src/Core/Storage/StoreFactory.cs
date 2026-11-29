
<<<<<<< TODO: Unmerged change from project 'Core(net10.0)', Before:
using System;
using System.Linq;
=======
using System.Linq;
>>>>>>> After
using System.Linq;
using Core.Abstractions;

namespace Core.Storage;

public static class StoreFactory
{
    public static ILibraryStore Create(string[] args, string dataFilePath)
    {
        bool useFile = args.Contains("--file");

        ILibraryStore baseStore = useFile
            ? new FileLibraryStore(dataFilePath)
            : new InMemoryLibraryStore(SampleData.Books());

        return new CachingLibraryStore(baseStore);
    }
}
